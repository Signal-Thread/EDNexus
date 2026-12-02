# Engineering reference data: sources

Facts only (who works on what, to which grade; where they are; how to unlock them). Nothing here is
copied wholesale from another project's files.

| Data | Source | Checked |
|---|---|---|
| `EngineerProgress` shapes (rank-up form has no `Progress`; `RankProgress` is a 0–100 percentage; `Acquainted`/`Barred` values) | Journal docs, elite-journal.readthedocs.io, "Station Services" | 2026-12-02 |
| Module grades, referrals, invite/unlock for the 20 bubble engineers | wiki.alioth.net "Elite: Dangerous/Engineers" (rev. April 2021), cross-checked against EDCD coriolis-data `modifications/modules.json` (2026-04) | 2026-12-02 |
| Module grades for the 5 Colonia engineers, and Caustic Sink Launcher | EDCD coriolis-data only | 2026-12-02 |
| Blueprint engineers | Derived at load from engineer module grades (`EngineeringCatalog`) | — |

Not verified, kept as they were:
- Professor Palin's base and unlock item (the 2021 wiki still lists Maia and Unknown Fragments).
- Mel Brandon's referral from Elvira Martuuk (coriolis-data has no referral data; widely reported).
- Where the two sources disagreed (coriolis-data gives Lei Cheung, Hera Tani and Juri Ishmaak Manifest
  Scanner grades the wiki does not; Ram Tah's Hatch Breaker G4 vs wiki G3), the wiki value is used.
