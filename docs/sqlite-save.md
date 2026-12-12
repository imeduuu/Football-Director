# SQLite save database

`BT.Data.SqliteSaveDatabase.Open(path)` opens or creates a save slot. It enables
foreign keys, switches the file to WAL journaling, creates schema v1 for a new
file, and applies migrations through schema v7 before returning. The caller owns
and disposes the returned object; use `Connection` for database operations.

```csharp
using var save = SqliteSaveDatabase.Open(savePath);
var connection = save.Connection;
```

The database directory is created when needed. The schema scripts are embedded
in `BT.Data`, so callers do not need to ship SQL files separately. Newer
unsupported schema versions fail explicitly. Back up save files before
migration; SQLite integrity and foreign key checks run during opening. Each
migration runs in its own transaction and the version is advanced after its
script.

## Migrations

The scripts live in `docs/migrations`.

- 005 (`005_match_event_records.sql`): creates `match_event_records`, a lossless
  event record table for simulator event kinds that the compact v1
  `match_events` projection cannot represent.
- 006 (`006_versioned_discipline.sql`): adds `discipline_id`,
  `source_competition_id` and `rules_package_id` to `player_discipline`,
  backfills them from existing rows and creates `ux_player_discipline_id` and
  `ix_discipline_source`.
- 007 (`007_generated_world.sql`): persists the generated world, described below.

## Generated world (schema v7)

Migration 007 stores everything that enters the canonical world hash, so a saved
world can be reloaded identically. Existing tables keep their shape; new data
lives in nullable columns or in side tables.

New columns (all `NULL` in saves created before v7):

- `world_generation.club_pool_version`, `world_generation.name_pool_version`
  and `world_generation.squad_size`.
- `players.role` (one of the 15 `BT.Core.Domain.Role` names).

New tables (all `WITHOUT ROWID`, with foreign keys that cascade on delete):

| Table | Content |
|---|---|
| `club_profiles` | One row per club: `division` (1 or 2), `squad_profile`, `reputation`, `primary_color` and `secondary_color` (`#RRGGBB`, uppercase, different), `stadium_capacity`, `transfer_budget`, `weekly_wage_budget`, and the derived `tactical_aggression` and `tactical_directness` (0-100). |
| `staff` | Staff members per club, with role `Manager`, `AssistantManager`, `Coach`, `Scout` or `Physio`; index `ix_staff_club`. |
| `player_positions` | Ordered positions per player (`position_order` 1-10, unique per player); order 1 is the primary position. |
| `player_visible_attributes` | The 18 visible attributes per player (values 1-99). `player_attributes` (v1) is a different projection and is not used here. |
| `player_hidden_attributes` | Potential, InjuryProneness, Adaptability, Loyalty and Professionalism per player (values 1-99). |
| `player_contracts` | Weekly wage, duration (1-5 years), promised role, bonuses and release clause. Without a promised role, bonuses must be 0 and the release clause `NULL`. |
| `club_squad_generation` | Squad generation summary per club (formation, target and actual mean OVR, attempts, selected attempt, band coverage, fallback and in-profile flags). |
| `club_squad_starters` | The 11 starters per club (`slot_no` 1-11); a player can appear once per club. |

Triggers:

- `trg_player_positions_primary_insert` and `trg_player_positions_primary_update`
  abort when a `position_order = 1` row does not match `players.position`.
- `trg_club_squad_starters_member` and `trg_club_squad_starters_member_update`
  abort when a starter is not a player of that club.

Known limits: nothing prevents changing `players.position` or `players.club_id`
of a player that is already in `player_positions` or `club_squad_starters`
(`SqliteWorldStore.Load` does detect a position mismatch). This is tracked in
[DECISIONES.md](DECISIONES.md).

### SqliteWorldStore

`BT.Data.SqliteWorldStore` writes and reads the generated world on an open
connection.

```csharp
using var save = SqliteSaveDatabase.Open(savePath);
var store = new SqliteWorldStore(save.Connection);
store.Import(world, parameters);      // GeneratedWorld, ParamsConfig
SavedWorld saved = store.Load();
```

- `Import` requires an empty save: it throws `InvalidOperationException` if
  `world_generation` or `clubs` have rows or `meta` already has `season_id`.
  The whole write is one transaction and is rolled back on any failure.
- It writes FIT and MOR of every player explicitly: FIT is
  `fitness.preseasonTarget` (must be a whole number in [0,100]) and MOR is
  `morale.initial`, both from `params.json`. The schema defaults are not used.
- It stores each club's tactical profile derived from `tacticalAi.clubProfiles`
  (see [PARAMETROS.md](PARAMETROS.md)). The value is saved at import time.
- It writes the initial season state to `meta`: `season_id='1'`,
  `season_day='0'`, `current_round='0'`.
- `Load` returns a `SavedWorld` with `World`, `ClubTactics`, `PlayerConditions`
  (FIT and MOR) and `Season`. Rebuilding the world from a save written by
  `Import` reproduces the committed golden hash (`WorldSerializer.ComputeHash`);
  `SqliteWorldStoreTests` checks it for 10 and 20 clubs.
- `Load` throws `InvalidOperationException` when data is missing or
  inconsistent (for example a missing contract, role, `meta` season key or
  starter, or a primary position that differs from `player_positions`).

### Migrating a v6 save

A v6 save migrates to v7 without data loss, but it does not contain a loadable
world: the new columns are `NULL` and the new tables are empty. `Load` rejects
it with `InvalidOperationException`, because the migration does not invent
data. A world has to be imported into an empty save.
