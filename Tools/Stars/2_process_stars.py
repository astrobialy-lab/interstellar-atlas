from pathlib import Path
import csv
import math
import struct
import shutil
from concurrent.futures import ProcessPoolExecutor, as_completed


# ============================================================
# Filtering
# ============================================================

# Keep stars with absolute G magnitude <= this value.
# Lower (more negative) magnitudes represent brighter stars.
MAX_ABSOLUTE_G_MAG = 2.0

# Maximum spherical distance from the Sun, in pc.
MAX_DISTANCE_PC = 1250.0

MAX_WORKERS = 20


# ============================================================
# Paths
# ============================================================

PROJECT_ROOT = Path(__file__).resolve().parents[2]

GAIA_RAW_DIR = PROJECT_ROOT / "DataRaw" / "Stars" / "downloaded"

# All processed star data is kept separately from the raw catalogues.
STARS_DIR = PROJECT_ROOT / "DataRaw" / "Stars"
STARS_DIR.mkdir(parents=True, exist_ok=True)

CHUNKS_DIR = STARS_DIR / "processed"
BUILD_CHUNKS_DIR = STARS_DIR / "processed_building"
BACKUP_CHUNKS_DIR = STARS_DIR / "processed_previous"


# ============================================================
# Binary star format
# ============================================================

# Keep this layout compatible with the existing Unity loader.
#
# uint64 source_id (Gaia DR3 source_id; always nonzero)
# float32 x, y, z
# float32 absolute_g_mag
# float32 bp_rp_intrinsic
# float32 Teff, logg, metallicity, radius
# float32 A0, AG, ABP, ARP, E(BP-RP)
# float32 mass, age
# int32 evolstage
# uint8 flags
#
# Total record size: 77 bytes.

STAR_STRUCT = struct.Struct("<Q16fiB")
assert STAR_STRUCT.size == 77


# ============================================================
# Flags
# ============================================================

HAS_GSPPHOT = 1 << 0


# ============================================================
# Helpers
# ============================================================

def safe_int(value, default=-1):
    if value is None or value == "":
        return default

    try:
        return int(value)
    except (ValueError, TypeError, OverflowError):
        return default


def safe_float(value):
    if value is None or value == "":
        return math.nan

    try:
        return float(value)
    except (ValueError, TypeError, OverflowError):
        return math.nan


def valid_number(value):
    return math.isfinite(value)


def require_columns(reader, required, csv_file):
    actual = set(reader.fieldnames or [])
    missing = set(required) - actual

    if missing:
        raise RuntimeError(
            f"{csv_file.name} is missing required columns: {sorted(missing)}"
        )


# ============================================================
# Coordinate conversion
# ============================================================

def radec_distance_to_xyz(ra_deg, dec_deg, distance_pc):
    """Convert ICRS RA/Dec to Sun-centered Galactic Cartesian coordinates.

    Axes:
        +X: Galactic center (l = 0 deg, b = 0 deg)
        +Y: North Galactic Pole (Unity Y)
        +Z: Galactic longitude l = 90 deg (Unity Z)

    The returned coordinate order matches the existing Unity convention:
    (Galactic X, Galactic Z, Galactic Y).
    """

    ra = math.radians(ra_deg)
    dec = math.radians(dec_deg)

    cos_dec = math.cos(dec)

    # ICRS equatorial Cartesian unit vector.
    x_eq = cos_dec * math.cos(ra)
    y_eq = cos_dec * math.sin(ra)
    z_eq = math.sin(dec)

    # Rotate from ICRS equatorial axes to Galactic axes.
    x_gal = (
        -0.0548755604162154 * x_eq
        -0.8734370902348850 * y_eq
        -0.4838350155487132 * z_eq
    )

    y_gal = (
        +0.4941094278755837 * x_eq
        -0.4448296299600112 * y_eq
        +0.7469822444972180 * z_eq
    )

    z_gal = (
        -0.8676661490190047 * x_eq
        -0.1980763734312015 * y_eq
        +0.4559837761750669 * z_eq
    )

    return (
        distance_pc * x_gal,
        distance_pc * z_gal,
        distance_pc * y_gal,
    )


# ============================================================
# Binary packing
# ============================================================

def pack_star(
    source_id,
    x,
    y,
    z,
    absolute_g_mag,
    bp_rp_intrinsic,
    teff,
    logg,
    metallicity,
    radius,
    a0,
    ag,
    abp,
    arp,
    ebp_rp,
    mass,
    age,
    evolstage,
    flags,
):
    return STAR_STRUCT.pack(
        int(source_id),
        float(x),
        float(y),
        float(z),
        float(absolute_g_mag),
        float(bp_rp_intrinsic),
        float(teff),
        float(logg),
        float(metallicity),
        float(radius),
        float(a0),
        float(ag),
        float(abp),
        float(arp),
        float(ebp_rp),
        float(mass),
        float(age),
        int(evolstage),
        int(flags),
    )


# ============================================================
# Gaia processing
# ============================================================

def process_gaia_healpix(csv_file):
    output_file = BUILD_CHUNKS_DIR / f"{csv_file.stem}.bin"

    total_rows = 0
    written_rows = 0
    skipped = 0

    try:

        with csv_file.open("r", encoding="utf-8", newline="") as f:

            reader = csv.DictReader(f)

            require_columns(
                reader,
                {
                    "source_id",
                    "ra",
                    "dec",
                    "parallax",
                    "phot_g_mean_mag",
                    "bp_rp",
                    "teff_gspphot",
                    "logg_gspphot",
                    "mh_gspphot",
                    "distance_gspphot",
                    "radius_gspphot",
                    "azero_gspphot",
                    "ag_gspphot",
                    "abp_gspphot",
                    "arp_gspphot",
                    "ebpminrp_gspphot",
                    "mg_gspphot",
                    "age_flame",
                    "evolstage_flame",
                },
                csv_file,
            )

            with output_file.open("wb") as out:

                for row in reader:

                    total_rows += 1

                    source_id = safe_int(row.get("source_id"), default=0)

                    ra = safe_float(row.get("ra"))
                    dec = safe_float(row.get("dec"))
                    parallax = safe_float(row.get("parallax"))

                    apparent_g_mag = safe_float(row.get("phot_g_mean_mag"))
                    absolute_g_mag = safe_float(row.get("mg_gspphot"))

                    bp_rp = safe_float(row.get("bp_rp"))
                    ebp_rp = safe_float(row.get("ebpminrp_gspphot"))

                    ag = safe_float(row.get("ag_gspphot"))

                    # Mass is optional and is no longer used for filtering.
                    # Keep it in the binary when available.
                    mass = safe_float(row.get("mass_flame"))

                    age = safe_float(row.get("age_flame"))
                    evolstage = safe_int(row.get("evolstage_flame"))

                    def skip_star():
                        nonlocal skipped
                        skipped += 1

                    # A Gaia source ID must be present and nonzero.
                    if source_id <= 0:
                        skip_star()
                        continue

                    # Calculate absolute magnitude if GSP-Phot did not provide it.
                    if not valid_number(absolute_g_mag):

                        if (
                            valid_number(apparent_g_mag)
                            and valid_number(parallax)
                            and parallax > 0
                        ):

                            distance_parallax = 1000.0 / parallax

                            absolute_g_mag = (
                                apparent_g_mag
                                - 5.0 * math.log10(distance_parallax / 10.0)
                            )

                            if valid_number(ag):
                                absolute_g_mag -= ag

                    # Calculate distance exclusively from Gaia parallax (mas).
                    if not valid_number(parallax) or parallax <= 0:
                        skip_star()
                        continue

                    distance = 1000.0 / parallax

                    if not valid_number(distance) or distance <= 0:
                        skip_star()
                        continue

                    if distance > MAX_DISTANCE_PC:
                        skip_star()
                        continue

                    if not (
                        valid_number(ra)
                        and valid_number(dec)
                        and -90.0 <= dec <= 90.0
                    ):
                        skip_star()
                        continue

                    # Require a valid absolute magnitude.
                    if not valid_number(absolute_g_mag):
                        skip_star()
                        continue

                    # Absolute magnitude selection.
                    # Keep stars brighter than or equal to the configured limit.
                    if absolute_g_mag > MAX_ABSOLUTE_G_MAG:
                        skip_star()
                        continue

                    # BP-RP is required.
                    if not valid_number(bp_rp):
                        skip_star()
                        continue

                    # Calculate intrinsic BP-RP when reddening is available.
                    # Otherwise, fall back to the observed BP-RP.
                    if valid_number(ebp_rp):

                        bp_rp_intrinsic = bp_rp - ebp_rp

                    else:

                        bp_rp_intrinsic = bp_rp

                    x, y, z = radec_distance_to_xyz(
                        ra,
                        dec,
                        distance,
                    )

                    teff = safe_float(row.get("teff_gspphot"))
                    logg = safe_float(row.get("logg_gspphot"))
                    metallicity = safe_float(row.get("mh_gspphot"))
                    radius = safe_float(row.get("radius_gspphot"))

                    a0 = safe_float(row.get("azero_gspphot"))
                    abp = safe_float(row.get("abp_gspphot"))
                    arp = safe_float(row.get("arp_gspphot"))

                    flags = 0

                    if valid_number(teff):
                        flags |= HAS_GSPPHOT

                    out.write(
                        pack_star(
                            source_id,
                            x, y, z,
                            absolute_g_mag,
                            bp_rp_intrinsic,
                            teff,
                            logg,
                            metallicity,
                            radius,
                            a0,
                            ag,
                            abp,
                            arp,
                            ebp_rp,
                            mass,
                            age,
                            evolstage,
                            flags,
                        )
                    )

                    written_rows += 1

    except Exception:

        if output_file.exists():
            output_file.unlink()

        raise

    print(
        f"Finished Gaia {csv_file.name}"
        f" | rows: {total_rows:,}"
        f" | written: {written_rows:,}"
        f" | skipped: {skipped:,}"
    )

    return written_rows, skipped


# ============================================================
# Main
# ============================================================

if __name__ == "__main__":

    print("======================================")
    print("Gaia DR3 processing")
    print("======================================")
    print()

    if not GAIA_RAW_DIR.exists():
        raise RuntimeError(
            f"Gaia download directory not found:\n{GAIA_RAW_DIR}"
        )

    gaia_csv_files = sorted(GAIA_RAW_DIR.glob("healpix_*.csv"))

    if not gaia_csv_files:
        raise RuntimeError(
            f"No Gaia HEALPix CSV files found in:\n{GAIA_RAW_DIR}"
        )

    print(f"Found {len(gaia_csv_files):,} Gaia HEALPix files.")
    print(f"Maximum distance: {MAX_DISTANCE_PC:,.0f} pc")
    print(f"Maximum absolute G magnitude: {MAX_ABSOLUTE_G_MAG}")
    print(f"Output staging directory:\n{BUILD_CHUNKS_DIR}")
    print()

    # --------------------------------------------------------
    # Create a fresh staging directory
    # --------------------------------------------------------

    # Existing processed data remains untouched until the new processing
    # has completed and passed validation.

    if BUILD_CHUNKS_DIR.exists():
        shutil.rmtree(BUILD_CHUNKS_DIR)

    BUILD_CHUNKS_DIR.mkdir(parents=True, exist_ok=True)

    total_gaia_written = 0
    total_skipped = 0
    failed_files = []

    # --------------------------------------------------------
    # Process Gaia HEALPix files in parallel
    # --------------------------------------------------------

    with ProcessPoolExecutor(max_workers=MAX_WORKERS) as executor:

        futures = {}

        for csv_file in gaia_csv_files:
            future = executor.submit(
                process_gaia_healpix,
                csv_file,
            )
            futures[future] = csv_file

        for future in as_completed(futures):
            csv_file = futures[future]

            try:
                written, skipped = future.result()
                total_gaia_written += written
                total_skipped += skipped

            except Exception as exc:
                print(
                    f"ERROR processing Gaia / {csv_file.name}: {exc}"
                )
                failed_files.append((csv_file.name, str(exc)))

    # --------------------------------------------------------
    # Processing results
    # --------------------------------------------------------

    print()
    print("======================================")
    print("PROCESSING RESULTS")
    print("======================================")
    print(f"Gaia stars written: {total_gaia_written:,}")
    print(f"Stars skipped: {total_skipped:,}")
    print(f"Files failed: {len(failed_files):,}")

    # Abort if any input failed; preserve previous processed data.
    if failed_files:
        shutil.rmtree(BUILD_CHUNKS_DIR, ignore_errors=True)
        print()
        print("FAILED. Previous processed data was preserved.")
        raise RuntimeError(
            f"{len(failed_files):,} input files failed. "
            f"First failed file: {failed_files[0][0]}"
        )

    # --------------------------------------------------------
    # Verify expected output files
    # --------------------------------------------------------

    expected_output_names = {
        f"{path.stem}.bin"
        for path in gaia_csv_files
    }

    actual_output_names = {
        path.name
        for path in BUILD_CHUNKS_DIR.glob("*.bin")
    }

    if actual_output_names != expected_output_names:
        missing = sorted(expected_output_names - actual_output_names)
        unexpected = sorted(actual_output_names - expected_output_names)

        shutil.rmtree(BUILD_CHUNKS_DIR, ignore_errors=True)

        raise RuntimeError(
            "Output file set mismatch.\n"
            f"Missing: {missing}\n"
            f"Unexpected: {unexpected}\n"
            "Previous processed data was preserved."
        )

    # --------------------------------------------------------
    # Validate binary sizes
    # --------------------------------------------------------

    for output_file in BUILD_CHUNKS_DIR.glob("*.bin"):
        if output_file.stat().st_size % STAR_STRUCT.size != 0:
            shutil.rmtree(BUILD_CHUNKS_DIR, ignore_errors=True)
            raise RuntimeError(
                f"Invalid binary size for {output_file.name}: "
                f"{output_file.stat().st_size} bytes is not divisible by "
                f"{STAR_STRUCT.size}. Previous processed data was preserved."
            )

    # --------------------------------------------------------
    # Replace existing processed data
    # --------------------------------------------------------

    print()
    print("All files processed successfully.")
    print("Replacing old processed data...")

    if CHUNKS_DIR.exists():
        if BACKUP_CHUNKS_DIR.exists():
            shutil.rmtree(BACKUP_CHUNKS_DIR)
        CHUNKS_DIR.rename(BACKUP_CHUNKS_DIR)

    try:
        BUILD_CHUNKS_DIR.rename(CHUNKS_DIR)

    except Exception:
        if not CHUNKS_DIR.exists() and BACKUP_CHUNKS_DIR.exists():
            BACKUP_CHUNKS_DIR.rename(CHUNKS_DIR)
        raise

    # Delete the old version only after the new version is installed.
    if BACKUP_CHUNKS_DIR.exists():
        shutil.rmtree(BACKUP_CHUNKS_DIR)

    # --------------------------------------------------------
    # Final report
    # --------------------------------------------------------

    output_files = list(CHUNKS_DIR.glob("*.bin"))

    print()
    print("======================================")
    print("GAIA DR3 PROCESSING COMPLETE")
    print("======================================")
    print(f"Gaia files processed: {len(gaia_csv_files):,}")
    print(f"Output HEALPix binaries: {len(output_files):,}")
    print(f"Gaia stars written: {total_gaia_written:,}")
    print(f"Stars skipped: {total_skipped:,}")
    print()
    print(f"Final output:\n{CHUNKS_DIR}")
