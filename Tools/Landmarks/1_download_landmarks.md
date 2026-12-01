
give the following prompt to AI and place the csv under DataRaw/Landmarks:






# Astronomical Landmarks — Research and CSV Generation

Act as an astronomical researcher and an engaging science communicator.

Research the following astronomical landmarks and create a scientifically accurate, engaging dataset for an interactive 3D visualization of the Milky Way.

## 1. Deliverable

Create one file: **`landmarks.csv`**

Preserve this exact CSV structure:

```csv
name,type,x_pc,y_pc,z_pc,short_description,paragraph_description
```

Exactly seven columns, in this order. Coordinates in parsecs, rounded to three decimal places. UTF-8 with BOM encoding.

Do not add columns or change the existing structure. No separate research report or bibliography is required.

## 2. Positions and scientific accuracy

Research the landmarks rather than relying solely on memorized knowledge.

Prioritize reliable astronomical catalogues, scientific publications and survey databases. Useful resources include SIMBAD, VizieR, Gaia Archive, SciX, NASA, ESA and published molecular-cloud catalogues.

For every landmark:

- Verify its identity, approximate position and distance.
- Prefer published measurements when available.
- Cross-check measurements when practical.
- For extended objects, use a representative center, centroid or documented position.
- For large structures, use a meaningful representative position from their published models.

**Estimates are explicitly allowed.** If reliable positional data is unavailable, use the best scientifically reasonable estimate based on available astronomical information. Do not omit a landmark simply because its position is uncertain.

However:
- Avoid arbitrary guesses and unrelated nearby coordinates.
- Make reasonable assumptions about representative positions.
- Do not imply greater accuracy than the available information supports.
- When an estimate is particularly uncertain, briefly acknowledge this in the description.

Use the project's Sun-centered Galactic Cartesian XYZ coordinate convention:

- Sun at (0, 0, 0).
- +X toward the Galactic Center.
- +Y toward Galactic longitude 90°.
- +Z toward the North Galactic Pole.

Maximum representative distance: **1,300 pc**, except the Galaxy Center, which must be retained at approximately 8,200 pc.

The Local Bubble must remain anchored at the origin as a visualization reference, not a measured center.

## 3. Visual categories and colors

Every landmark must belong to exactly one primary visual category, compatible with the Unity `NormalizeTypeCode()` function.

| Category | Color | Example type labels |
|---|---|---|
| Stars, clusters and stellar associations | Gold/orange `#FFB52E` | Star, Open star cluster, OB association |
| Dust clouds and nebulae | Purple `#C879D9` | Molecular cloud, Dark nebula, Emission nebula, Supernova remnant |
| Extended interstellar structures | Turquoise `#45D6B0` | Interstellar structure (shell), Interstellar structure (ring), Interstellar structure (wave) |

Important classification rules:

- Stellar associations belong to the gold category.
- Every association type must contain `association`.
- Every cluster type must contain `cluster`.
- Every molecular cloud type must contain `cloud`.
- Extended structures must contain `structure`, `shell` or `wave`. For rings, always use `Interstellar structure (ring)`.
- Avoid combining keywords from different visual categories in the same type label. Choose the primary identity.
- Do not classify stellar associations as ordinary clouds or extended structures.
- Do not classify nebulae containing young stars as clusters unless the cluster is the primary object.

Special cases:
- Sun and Galaxy Center: type exactly `Point`.
- Local Bubble: type exactly `Cavity in the ISM`.

The order of keyword detection in the Unity script matters. Make sure type labels cannot accidentally trigger the wrong category.

## 4. Engaging descriptions

The descriptions will appear in an interactive VR experience. Write for curious visitors, not professional astronomers.

**Short description:** One engaging sentence, approximately 15–25 words.

**Paragraph description:** Approximately 40–80 words, preferably 2–4 sentences.

Focus on interesting and memorable facts, such as:

- Unusual physical properties or phenomena.
- Spectacular sizes and scales.
- Interesting shapes and appearances.
- Star formation and stellar evolution.
- Connections to other astronomical objects.
- Surprising discoveries and historical facts.

Write like an enthusiastic astronomy guide explaining something fascinating to a visitor.

Use accessible English, avoid unnecessary jargon, and make every description specific to its landmark.

Research factual claims and avoid inventing facts, exaggerated comparisons or presenting hypotheses as established discoveries.

## 5. Landmark list

Research exactly these landmarks. Preserve their names and do not add unrelated objects.

**Open and embedded star clusters**

Alpha Persei Cluster (Melotte 20), Butterfly Cluster (M6), Coma Berenices Cluster (Melotte 111), Hyades Cluster, IC 2391, IC 2602 (Southern Pleiades), IC 348, IC 4665, M34 (NGC 1039), M35 (NGC 2168), M38 (NGC 1912), M39 (NGC 7092), M44 (Praesepe / Beehive Cluster), M67 (NGC 2682), NGC 1333, NGC 1502, NGC 1980, NGC 2232, NGC 2264 (Christmas Tree Cluster), NGC 2451, NGC 2516, NGC 2547, NGC 3532 (Wishing Well Cluster), NGC 6633, NGC 752, Pleiades (M45), Ptolemy's Cluster (M7).

**Nebulae and supernova remnants**

Barnard's Loop, California Nebula (NGC 1499), Cat's Eye Nebula (NGC 6543), Cave Nebula (Sh2-155), Coalsack Nebula, Cocoon Nebula (IC 5146), Dumbbell Nebula (M27), Elephant Trunk Nebula (IC 1396), Flaming Star Nebula (IC 405), Gum Nebula, Helix Nebula (NGC 7293), Horsehead Nebula (Barnard 33) & Flame Nebula, Iris Nebula (NGC 7023), M78 Reflection Nebula, North America Nebula (NGC 7000), NGC 2023 Reflection Nebula, Orion Nebula (M42) / Trapezium Cluster, Owl Nebula (M97), Pelican Nebula (IC 5070), Pipe Nebula, Ring Nebula (M57), Running Man Nebula (NGC 1977), Sh2-216 Planetary Nebula, Skull Nebula (NGC 246), Spaghetti Nebula (Simeis 147), Veil Nebula (Cygnus Loop), Vela Supernova Remnant, Witch Head Nebula (IC 2118).

**Molecular clouds, associations and ISM structures**

Aquila Rift, Barnard 68 Dark Cloud, Cepheus Flare, Cepheus OB2 Association, Chamaeleon Clouds, Corona Australis Cloud, Lambda Orionis Ring, Local Bubble / Local Chimney, Lupus Molecular Clouds, Lynds 1622 (Boogeyman Nebula), MBM 12 Molecular Cloud, Monoceros R2 Molecular Cloud, Musca Molecular Cloud, Orion A Molecular Cloud, Orion B Molecular Cloud, Orion OB1 Association, Perseus Molecular Cloud, Perseus OB2 Association, Rho Ophiuchi Cloud Complex, Scorpius-Centaurus OB Association, Serpens Molecular Cloud, Taurus Molecular Cloud, Taurus-Auriga Association, Vela Molecular Ridge, Vela OB2 Association, Polaris Flare, Vela C, Upper Scorpius Association, Upper Centaurus-Lupus Association, Lower Centaurus-Crux Association, Per-Tau Shell, Tau Ring, Radcliffe Wave.

**Stars**

ζ Ophiuchi, HD 147889, ε Persei, λ Orionis A (Meissa), θ¹ Orionis C.

**Reference points**

Sun, Galaxy Center.

## 6. Final validation

Before generating the CSV:

- Ensure every requested landmark is included.
- Ensure no duplicate names exist.
- Check that all positions and distances are scientifically plausible.
- Ensure all coordinates follow the project's convention.
- Check that every type maps to the correct Unity prefab and color.
- Make sure the descriptions are engaging, accurate and individually written.
- Validate that the CSV contains exactly seven columns, with valid numerical coordinates and correctly escaped text.

Deliver the actual `landmarks.csv` file.

**The goal is a scientifically credible and visually consistent Milky Way dataset with engaging descriptions. Prefer reliable measurements, but use sensible estimates rather than leaving the visualization incomplete.**