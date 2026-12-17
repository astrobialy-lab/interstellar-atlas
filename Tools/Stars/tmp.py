from pathlib import Path
import struct
import math
import heapq


# ============================================================
# Configuration
# ============================================================

PROJECT_ROOT = Path(__file__).resolve().parents[2]
CHUNKS_DIR = PROJECT_ROOT / "DataRaw" / "Stars" / "processed"

TOP_N = 2

# Same binary format as your Unity loader.
STAR_STRUCT = struct.Struct("<Q16fiB")
assert STAR_STRUCT.size == 77


# ============================================================
# Main
# ============================================================

def main():

    if not CHUNKS_DIR.exists():
        raise RuntimeError(f"Directory not found: {CHUNKS_DIR}")

    files = sorted(CHUNKS_DIR.glob("*.bin"))

    if not files:
        raise RuntimeError(f"No binary files found in {CHUNKS_DIR}")

    # Keep the two smallest (brightest) magnitudes.
    brightest = []

    total_stars = 0
    invalid_magnitudes = 0

    for file_index, file_path in enumerate(files, start=1):

        with file_path.open("rb") as f:

            while True:

                data = f.read(STAR_STRUCT.size)

                if not data:
                    break

                if len(data) != STAR_STRUCT.size:
                    raise RuntimeError(
                        f"Corrupted record in {file_path.name}"
                    )

                values = STAR_STRUCT.unpack(data)

                source_id = values[0]

                # First 3 floats are Unity coordinates.
                x, y, z = values[1:4]

                # Fourth float is absolute G magnitude.
                absolute_g = values[4]

                total_stars += 1

                if not math.isfinite(absolute_g):
                    invalid_magnitudes += 1
                    continue

                # Unity coordinate convention:
                # X = Galactic X
                # Y = Galactic Z
                # Z = Galactic Y

                gal_x = x
                gal_y = z
                gal_z = y

                distance = math.sqrt(
                    gal_x**2 + gal_y**2 + gal_z**2
                )

                if distance > 0:

                    l = math.degrees(
                        math.atan2(gal_y, gal_x)
                    ) % 360.0

                    b = math.degrees(
                        math.asin(max(-1.0, min(1.0, gal_z / distance)))
                    )

                else:
                    l = 0.0
                    b = 0.0

                star = (
                    absolute_g,
                    source_id,
                    distance,
                    l,
                    b,
                    file_path.name,
                )

                if len(brightest) < TOP_N:
                    heapq.heappush(
                        brightest,
                        (-absolute_g, star),
                    )

                elif absolute_g < -brightest[0][0]:
                    heapq.heapreplace(
                        brightest,
                        (-absolute_g, star),
                    )

        if file_index % 100 == 0:
            print(f"Scanned {file_index}/{len(files)} files...")

    # ========================================================
    # Results
    # ========================================================

    results = sorted(
        [item[1] for item in brightest],
        key=lambda star: star[0],
    )

    print()
    print("=" * 65)
    print("BRIGHTEST STARS IN PROCESSED GAIA DATA")
    print("=" * 65)

    for rank, star in enumerate(results, start=1):

        absolute_g, source_id, distance, l, b, filename = star

        print()
        print(f"RANK #{rank}")
        print("-" * 40)
        print(f"Source ID:       {source_id}")
        print(f"Absolute G:      {absolute_g:.6f}")
        print(f"Distance:        {distance:.3f} pc")
        print(f"Galactic l:      {l:.5f} deg")
        print(f"Galactic b:      {b:.5f} deg")
        print(f"Source file:     {filename}")

    print()
    print("=" * 65)
    print(f"Total stars scanned:    {total_stars:,}")
    print(f"Invalid magnitudes:     {invalid_magnitudes:,}")
    print("=" * 65)


if __name__ == "__main__":
    main()