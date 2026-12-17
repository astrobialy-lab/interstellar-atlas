from __future__ import annotations

import csv
import os
import shutil
import time

from pathlib import Path
from concurrent.futures import ThreadPoolExecutor, as_completed

from astroquery.gaia import Gaia


# =============================================================================
# IMPORTANT: GAIA AUTHENTICATION AND QUERY LIMITS
# =============================================================================
#
# This script intentionally uses anonymous/guest access.
# Do not add Gaia.login() or load credentials here.
#
# Guest queries are limited to 50,000 returned rows per query. We request at
# most 40,000 rows and paginate using source_id > last_source_id.
#
# Each page is downloaded and validated before it is appended to the combined
# CSV. Failed downloads OR failed CSV validation are retried.
# A failed partition is also restarted from the beginning.
#
# =============================================================================


# =============================================================================
# Paths
# =============================================================================

PROJECT_ROOT = Path(__file__).resolve().parents[2]

RAW_DIR = PROJECT_ROOT / "DataRaw" / "Stars" / "downloaded"
RAW_DIR.mkdir(parents=True, exist_ok=True)


# =============================================================================
# HEALPix configuration
# =============================================================================

LEVEL = 3
NPIXELS = 12 * 4**LEVEL
DIVISOR = 2 ** (59 - 2 * LEVEL)


# =============================================================================
# Distance filter
# =============================================================================

MAX_DISTANCE_PC = 2000.0

MIN_PARALLAX_MAS = 1000.0 / MAX_DISTANCE_PC


# =============================================================================
# Download and retry configuration
# =============================================================================

# Stay below the 50,000-row anonymous query limit.
PAGE_SIZE = 40_000

# Number of partitions downloaded concurrently.
MAX_WORKERS = 20

# Retries for each COUNT query and each page download/validation.
QUERY_RETRIES = 5

# Base delay between retries. Actual delay is base * attempt number.
RETRY_DELAY_SECONDS = 30

# Total attempts for a complete partition (including the first attempt).
# A partition restart is a safety net for failures outside page retrieval,
# such as final CSV validation or writing the combined file.
PARTITION_ATTEMPTS = 2


# =============================================================================
# CSV schema
# =============================================================================

CSV_COLUMNS = [
    "source_id",

    # Gaia astrometry
    "ra",
    "dec",
    "parallax",

    # Gaia photometry
    "phot_g_mean_mag",
    "bp_rp",

    # GSP-Phot
    "teff_gspphot",
    "logg_gspphot",
    "mh_gspphot",

    "distance_gspphot",
    "radius_gspphot",

    # Extinction
    "azero_gspphot",
    "ag_gspphot",
    "abp_gspphot",
    "arp_gspphot",
    "ebpminrp_gspphot",

    # Absolute magnitude
    "mg_gspphot",

    # FLAME
    "mass_flame",
    "age_flame",
    "evolstage_flame",
]

GAIA_SOURCE_COLUMNS = {
    "source_id",
    "ra",
    "dec",
    "parallax",
    "phot_g_mean_mag",
    "bp_rp",
}

SELECT_COLUMNS = ", ".join(
    "g." + name if name in GAIA_SOURCE_COLUMNS else "ap." + name
    for name in CSV_COLUMNS
)


# =============================================================================
# ADQL query components
# =============================================================================

FROM_JOIN = """
    FROM gaiadr3.gaia_source AS g

    LEFT OUTER JOIN gaiadr3.astrophysical_parameters AS ap
        ON g.source_id = ap.source_id
"""


def get_partition_filters(source_id_min: int, source_id_max: int) -> str:
    """Return the shared filters for one HEALPix partition."""

    return f"""
        g.source_id >= {source_id_min}
        AND g.source_id < {source_id_max}

        AND g.parallax IS NOT NULL
        AND g.parallax >= {MIN_PARALLAX_MAS}

        AND g.ra IS NOT NULL
        AND g.dec IS NOT NULL
    """


# =============================================================================
# Gaia query helpers
# =============================================================================


def execute_count_query(query: str, healpix: int) -> int:
    """Execute a COUNT query, retrying request and result-parsing failures."""

    last_error = None

    for attempt in range(1, QUERY_RETRIES + 1):
        try:
            job = Gaia.launch_job_async(
                query,
                verbose=False,
            )

            results = job.get_results()

            if len(results) != 1:
                raise RuntimeError(
                    f"Unexpected COUNT result for partition {healpix}."
                )

            count_text = str(results["row_count"][0]).strip()

            if not count_text:
                raise ValueError("Gaia returned an empty COUNT value.")

            row_count = int(count_text)

            if row_count < 0:
                raise ValueError(f"Invalid negative COUNT value: {row_count}.")

            return row_count

        except Exception as exc:
            last_error = exc

            print(
                f"RETRY {healpix}: COUNT query failed "
                f"({attempt}/{QUERY_RETRIES}): {exc}"
            )

            if attempt < QUERY_RETRIES:
                delay = RETRY_DELAY_SECONDS * attempt
                print(f"  Retrying COUNT query in {delay} seconds...")
                time.sleep(delay)

    raise RuntimeError(
        f"COUNT query failed for partition {healpix} "
        f"after {QUERY_RETRIES} attempts. Last error: {last_error}"
    ) from last_error


def execute_page_query(
    query: str,
    page_file: Path,
    healpix: int,
    page_index: int,
    source_id_min: int,
    source_id_max: int,
    last_source_id: int,
    expected_page_rows: int,
) -> tuple[int, int]:
    """
    Download and validate one CSV page, retrying both operations.

    Validation includes the CSV header, source_id values, partition bounds,
    strict source_id ordering, and the expected number of rows.

    Returns:
        (number_of_rows, last_source_id_in_page)
    """

    last_error = None

    for attempt in range(1, QUERY_RETRIES + 1):
        # Never validate a file left over from a previous attempt.
        if page_file.exists():
            page_file.unlink()

        try:
            # -------------------------------------------------
            # Download
            # -------------------------------------------------

            Gaia.launch_job_async(
                query,
                dump_to_file=True,
                output_format="csv",
                output_file=str(page_file),
                verbose=False,
            )

            if not page_file.exists():
                raise RuntimeError("Gaia did not create the CSV file.")

            if page_file.stat().st_size == 0:
                raise RuntimeError("Gaia returned an empty CSV file.")

            # -------------------------------------------------
            # Validate the complete downloaded page
            # -------------------------------------------------

            page_rows = 0
            previous_source_id = last_source_id

            with page_file.open(
                "r",
                encoding="utf-8-sig",
                newline="",
            ) as page_input:
                reader = csv.DictReader(page_input)

                if not reader.fieldnames:
                    raise RuntimeError("Missing CSV header.")

                missing = set(CSV_COLUMNS) - set(reader.fieldnames)

                if missing:
                    raise RuntimeError(
                        f"Page is missing columns: {sorted(missing)}"
                    )

                for csv_line, row in enumerate(reader, start=2):
                    source_id_text = row.get("source_id")

                    if (
                        source_id_text is None
                        or not source_id_text.strip()
                    ):
                        raise ValueError(
                            f"Empty source_id at CSV line {csv_line}."
                        )

                    try:
                        source_id = int(source_id_text.strip())
                    except ValueError as exc:
                        raise ValueError(
                            f"Invalid source_id at CSV line {csv_line}: "
                            f"{source_id_text!r}"
                        ) from exc

                    if not source_id_min <= source_id < source_id_max:
                        raise RuntimeError(
                            f"Source ID {source_id} is outside "
                            f"partition {healpix}."
                        )

                    # Compare against the preceding page's last ID as well,
                    # so ordering is checked across page boundaries.
                    if source_id <= previous_source_id:
                        raise RuntimeError(
                            f"Duplicate or unordered source ID: {source_id}. "
                            f"Previous ID: {previous_source_id}. "
                            f"CSV line: {csv_line}."
                        )

                    previous_source_id = source_id
                    page_rows += 1

                    if page_rows > expected_page_rows:
                        raise RuntimeError(
                            f"Page contains more rows than expected: "
                            f"{page_rows} > {expected_page_rows}."
                        )

            # A short or overlong page is not accepted. Retry the request.
            if page_rows != expected_page_rows:
                raise RuntimeError(
                    f"Unexpected page size: expected {expected_page_rows:,}, "
                    f"received {page_rows:,}."
                )

            return page_rows, previous_source_id

        except Exception as exc:
            last_error = exc

            # Remove a bad/partial download before retrying.
            if page_file.exists():
                page_file.unlink()

            print(
                f"RETRY {healpix} page {page_index}: "
                f"attempt {attempt}/{QUERY_RETRIES} failed: {exc}"
            )

            if attempt < QUERY_RETRIES:
                delay = RETRY_DELAY_SECONDS * attempt
                print(f"  Retrying page in {delay} seconds...")
                time.sleep(delay)

    raise RuntimeError(
        f"Page {page_index} of partition {healpix} failed after "
        f"{QUERY_RETRIES} attempts. Last error: {last_error}"
    ) from last_error


# =============================================================================
# Existing CSV validation
# =============================================================================


def inspect_existing_csv(
    path: Path,
    expected_rows: int,
    source_id_min: int,
    source_id_max: int,
) -> tuple[bool, int]:
    """Check whether a combined CSV is complete and usable."""

    if not path.exists() or path.stat().st_size == 0:
        return False, 0

    try:
        with path.open(
            "r",
            encoding="utf-8-sig",
            newline="",
        ) as f:
            reader = csv.DictReader(f)

            if not reader.fieldnames:
                return False, 0

            missing = set(CSV_COLUMNS) - set(reader.fieldnames)

            if missing:
                return False, 0

            count = 0
            previous_source_id = source_id_min - 1

            for row in reader:
                source_id_text = row.get("source_id")

                if source_id_text is None or not source_id_text.strip():
                    return False, count

                source_id = int(source_id_text.strip())

                if not source_id_min <= source_id < source_id_max:
                    return False, count

                if source_id <= previous_source_id:
                    return False, count

                previous_source_id = source_id
                count += 1

        return count == expected_rows, count

    except Exception:
        return False, 0


# =============================================================================
# Download one HEALPix partition (single attempt)
# =============================================================================


def _download_healpix_once(healpix: int):
    source_id_min = healpix * DIVISOR
    source_id_max = (healpix + 1) * DIVISOR

    output_file = RAW_DIR / f"healpix_{healpix:05d}.csv"

    # Temporary combined CSV. The final CSV is not replaced until validated.
    temp_file = RAW_DIR / f"healpix_{healpix:05d}.csv.part"

    # Temporary directory containing individual downloaded pages.
    page_dir = RAW_DIR / f".healpix_{healpix:05d}_pages"

    start_time = time.perf_counter()

    # Skip partitions that already have a final CSV, as in the original script.
    if output_file.exists():
        print(f"SKIP {healpix}: {output_file.name} already exists.")
        return

    # Remove temporary data from an interrupted or failed previous attempt.
    if temp_file.exists():
        temp_file.unlink()

    if page_dir.exists():
        shutil.rmtree(page_dir)

    page_dir.mkdir(parents=True, exist_ok=True)

    try:
        filters = get_partition_filters(
            source_id_min,
            source_id_max,
        )

        # -----------------------------------------------------
        # Count expected rows
        # -----------------------------------------------------

        count_query = f"""
            SELECT COUNT(*) AS row_count

            {FROM_JOIN}

            WHERE {filters}
        """

        expected_rows = execute_count_query(
            count_query,
            healpix,
        )

        print(
            f"Partition {healpix}: "
            f"{expected_rows:,} expected rows."
        )

        # -----------------------------------------------------
        # Start combined CSV
        # -----------------------------------------------------

        total_rows = 0
        last_source_id = source_id_min - 1
        page_index = 0

        with temp_file.open(
            "w",
            encoding="utf-8",
            newline="",
        ) as combined:
            writer = csv.DictWriter(
                combined,
                fieldnames=CSV_COLUMNS,
                extrasaction="ignore",
            )

            writer.writeheader()

            # -------------------------------------------------
            # Download pages
            # -------------------------------------------------

            while total_rows < expected_rows:
                page_file = page_dir / f"page_{page_index:05d}.csv"

                query = f"""
                    SELECT TOP {PAGE_SIZE}

                        {SELECT_COLUMNS}

                    {FROM_JOIN}

                    WHERE
                        {filters}

                        AND g.source_id > {last_source_id}

                    ORDER BY g.source_id
                """

                expected_remaining = expected_rows - total_rows
                expected_page_rows = min(PAGE_SIZE, expected_remaining)

                page_start = time.perf_counter()

                # Download AND validate are both inside this retry function.
                page_rows, page_last_source_id = execute_page_query(
                    query,
                    page_file,
                    healpix,
                    page_index,
                    source_id_min,
                    source_id_max,
                    last_source_id,
                    expected_page_rows,
                )

                # -------------------------------------------------
                # Append only after the entire page has passed validation
                # -------------------------------------------------

                with page_file.open(
                    "r",
                    encoding="utf-8-sig",
                    newline="",
                ) as page_input:
                    reader = csv.DictReader(page_input)

                    for row in reader:
                        writer.writerow({
                            column: row.get(column, "")
                            for column in CSV_COLUMNS
                        })

                total_rows += page_rows
                last_source_id = page_last_source_id
                page_index += 1

                elapsed = time.perf_counter() - page_start

                print(
                    f"  Page {page_index}: "
                    f"{page_rows:,} rows | "
                    f"Total: {total_rows:,}/{expected_rows:,} | "
                    f"{elapsed:.1f}s"
                )

                page_file.unlink()

        # -----------------------------------------------------
        # Validate complete combined CSV
        # -----------------------------------------------------

        complete, actual_rows = inspect_existing_csv(
            temp_file,
            expected_rows,
            source_id_min,
            source_id_max,
        )

        if not complete:
            raise RuntimeError(
                f"Final validation failed for partition {healpix}: "
                f"expected {expected_rows:,}, got {actual_rows:,}."
            )

        # -----------------------------------------------------
        # Commit download
        # -----------------------------------------------------

        os.replace(temp_file, output_file)

        elapsed = (time.perf_counter() - start_time) / 60.0

        print(
            f"OK {healpix}/{NPIXELS - 1} | "
            f"{total_rows:,} rows | "
            f"{output_file.stat().st_size / (1024**2):.2f} MB | "
            f"{elapsed:.2f} min"
        )

    except Exception:
        # Never leave an incomplete combined CSV that could be mistaken
        # for a completed partition.
        if temp_file.exists():
            temp_file.unlink()
        raise

    finally:
        if page_dir.exists():
            shutil.rmtree(page_dir)


# =============================================================================
# Download one HEALPix partition (with full-partition retries)
# =============================================================================


def download_healpix(healpix: int):
    """Retry the complete partition if a failure escapes page-level retries."""

    last_error = None

    for attempt in range(1, PARTITION_ATTEMPTS + 1):
        try:
            return _download_healpix_once(healpix)

        except Exception as exc:
            last_error = exc

            print(
                f"PARTITION {healpix} FAILED: "
                f"attempt {attempt}/{PARTITION_ATTEMPTS}: {exc}"
            )

            if attempt < PARTITION_ATTEMPTS:
                delay = RETRY_DELAY_SECONDS * attempt
                print(
                    f"  Restarting partition {healpix} "
                    f"in {delay} seconds..."
                )
                time.sleep(delay)

    raise RuntimeError(
        f"Partition {healpix} failed after {PARTITION_ATTEMPTS} "
        f"full attempts. Last error: {last_error}"
    ) from last_error


# =============================================================================
# Main download
# =============================================================================


def main():
    print("=" * 65)
    print("GAIA DR3 DOWNLOADER - GUEST MODE WITH PAGINATION")
    print("=" * 65)

    print("Authentication: DISABLED")
    print(f"HEALPix level: {LEVEL}")
    print(f"Partitions: {NPIXELS:,}")
    print(f"Maximum distance: {MAX_DISTANCE_PC:,.0f} pc")
    print(f"Minimum parallax: {MIN_PARALLAX_MAS:.3f} mas")
    print(f"Page size: {PAGE_SIZE:,}")
    print(f"Workers: {MAX_WORKERS}")
    print(f"Page/COUNT retries: {QUERY_RETRIES}")
    print(f"Full partition attempts: {PARTITION_ATTEMPTS}")
    print(f"Output: {RAW_DIR}")
    print()

    failures = []

    # ---------------------------------------------------------
    # Download partitions
    # ---------------------------------------------------------

    with ThreadPoolExecutor(max_workers=MAX_WORKERS) as executor:
        futures = {
            executor.submit(download_healpix, hp): hp
            for hp in range(NPIXELS)
        }

        for future in as_completed(futures):
            healpix = futures[future]

            try:
                future.result()

            except Exception as exc:
                failures.append(healpix)
                print(f"FAILED {healpix}: {exc}")

    # ---------------------------------------------------------
    # Final report
    # ---------------------------------------------------------

    print()
    print("=" * 65)
    print("GAIA DOWNLOAD RESULTS")
    print("=" * 65)

    print(f"Total partitions: {NPIXELS:,}")
    print(f"Completed or already present: {NPIXELS - len(failures):,}")
    print(f"Failed: {len(failures):,}")

    if failures:
        print(f"Failed partitions: {sorted(failures)}")
        raise RuntimeError(
            f"{len(failures)} Gaia partitions failed after automatic retries. "
            "Run the script again to retry those partitions."
        )

    print()
    print("ALL GAIA PARTITIONS DOWNLOADED AND VALIDATED.")
    print(f"Output directory: {RAW_DIR}")


if __name__ == "__main__":
    main()
