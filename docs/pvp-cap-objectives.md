# Golden Cap and Cap Heist (draft)
Both modes are available through Play, not Co-op. Existing mode IDs are preserved; Golden Cap=7, Cap Heist=8. They support timed matches or fixed objective score limits.

- Golden Cap: one neutral cap, one point per full second carried, first to 60. Any elimination drops it; an eligible surviving snatcher takes it immediately. The carrier wears the golden cap and is visible on the HUD and minimap. Ordinary eliminations do not score.
- Cap Heist: two team-owned caps; steal the opposing cap, bring it home while your own is at base. First to three captures. Friendly players recover a dropped team cap by touching it. Team capture totals are independent of departures or team changes.
- Dropped objectives return after 15 seconds, invalid carriers return the objective home, and spawn-protected drones cannot pick up either objective.
- Positions prefer authored A/B/C markers when available, otherwise derive from map spawns. Both objective modes need map-by-map reachability, symmetry and pacing playtests. Bots pursue objectives using their existing navigation; escort and coordinated defense are not implemented.
- Replicated positions and ownership support late join. Migration restores scores but resets the objectives to their homes.
- Final objective highlights record host-side scoring player pose history for cap collections, Golden Cap holds, and Cap Heist captures; Domination shows the scoring point and a defender when present. The replay reconstructs movement and the cap, not every shot or pose animation. Timed matches and objective matches can also play the highest-rated combat clip; score-limit elimination modes retain their decisive kill. A scoring snatch retains its kill replay.
- New modes need Unity compilation, multiplayer/host migration, bot, mobile layout and arena tests before merge.
