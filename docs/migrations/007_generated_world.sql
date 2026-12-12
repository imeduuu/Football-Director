-- Generated world persistence (schema v7, E06-10 decisions D1 and D6).
-- Applied transactionally by SqliteSaveDatabase; version is advanced after this script.
-- Stores everything that enters the canonical world hash so a saved world can be reloaded bit-for-bit.
-- Existing tables keep their shape: clubs and players are only extended with nullable columns
-- and per-club / per-player data lives in 1:1 or 1:N side tables.

-- Versions of the pools and the squad size used by the generator. NULL in saves created before v7.
ALTER TABLE world_generation ADD COLUMN club_pool_version TEXT CHECK (club_pool_version IS NULL OR length(trim(club_pool_version)) BETWEEN 1 AND 40);
ALTER TABLE world_generation ADD COLUMN name_pool_version TEXT CHECK (name_pool_version IS NULL OR length(trim(name_pool_version)) BETWEEN 1 AND 40);
ALTER TABLE world_generation ADD COLUMN squad_size INTEGER CHECK (squad_size IS NULL OR squad_size >= 11);

-- Tactical role of the player (BT.Core.Domain.Role). NULL in saves created before v7.
ALTER TABLE players ADD COLUMN role TEXT CHECK (role IS NULL OR role IN (
    'Goalkeeper','SweeperKeeper','CentreBackMarker','BallPlayingCentreBack','DefensiveFullBack','WingBack',
    'DefensiveMidfielderDestroyer','DefensiveMidfielderPlaymaker','BoxToBoxMidfielder','AttackingMidfielderPlaymaker',
    'Winger','InvertedWinger','AdvancedForward','TargetForward','PressingForward'
));

-- Club attributes beyond id/name/nationality, plus the derived tactical profile (decision D1).
CREATE TABLE club_profiles (
    club_id             TEXT PRIMARY KEY NOT NULL,
    division            INTEGER NOT NULL CHECK (division IN (1, 2)),
    squad_profile       TEXT NOT NULL CHECK (squad_profile IN ('Favorite','UpperHalf','LowerHalf','RelegationCandidate')),
    reputation          INTEGER NOT NULL CHECK (reputation BETWEEN 1 AND 100),
    primary_color       TEXT NOT NULL CHECK (length(primary_color) = 7 AND primary_color GLOB '#[0-9A-F][0-9A-F][0-9A-F][0-9A-F][0-9A-F][0-9A-F]'),
    secondary_color     TEXT NOT NULL CHECK (length(secondary_color) = 7 AND secondary_color GLOB '#[0-9A-F][0-9A-F][0-9A-F][0-9A-F][0-9A-F][0-9A-F]'),
    stadium_capacity    INTEGER NOT NULL CHECK (stadium_capacity BETWEEN 5000 AND 85000),
    transfer_budget     INTEGER NOT NULL CHECK (transfer_budget >= 0),
    weekly_wage_budget  INTEGER NOT NULL CHECK (weekly_wage_budget >= 0),
    tactical_aggression INTEGER NOT NULL CHECK (tactical_aggression BETWEEN 0 AND 100),
    tactical_directness INTEGER NOT NULL CHECK (tactical_directness BETWEEN 0 AND 100),
    CHECK (primary_color <> secondary_color),
    FOREIGN KEY (club_id) REFERENCES clubs(club_id) ON UPDATE RESTRICT ON DELETE CASCADE
) WITHOUT ROWID;

CREATE TABLE staff (
    staff_id TEXT PRIMARY KEY NOT NULL CHECK (length(staff_id) BETWEEN 1 AND 120),
    club_id  TEXT NOT NULL,
    name     TEXT NOT NULL CHECK (length(trim(name)) > 0),
    role     TEXT NOT NULL CHECK (role IN ('Manager','AssistantManager','Coach','Scout','Physio')),
    FOREIGN KEY (club_id) REFERENCES clubs(club_id) ON UPDATE RESTRICT ON DELETE CASCADE
) WITHOUT ROWID;

CREATE INDEX ix_staff_club ON staff(club_id, staff_id);

-- Ordered positions of a player; order 1 is the primary position stored in players.position.
CREATE TABLE player_positions (
    player_id      TEXT NOT NULL,
    position_order INTEGER NOT NULL CHECK (position_order BETWEEN 1 AND 10),
    position       TEXT NOT NULL CHECK (position IN ('GK','CB','LB','RB','DM','CM','AM','LW','RW','ST')),
    PRIMARY KEY (player_id, position_order),
    UNIQUE (player_id, position),
    FOREIGN KEY (player_id) REFERENCES players(player_id) ON UPDATE RESTRICT ON DELETE CASCADE
) WITHOUT ROWID;

CREATE TRIGGER trg_player_positions_primary_insert
BEFORE INSERT ON player_positions
WHEN NEW.position_order = 1
 AND NOT EXISTS (SELECT 1 FROM players p WHERE p.player_id = NEW.player_id AND p.position = NEW.position)
BEGIN
    SELECT RAISE(ABORT, 'The first player position must match players.position.');
END;

CREATE TRIGGER trg_player_positions_primary_update
BEFORE UPDATE OF position_order, position ON player_positions
WHEN NEW.position_order = 1
 AND NOT EXISTS (SELECT 1 FROM players p WHERE p.player_id = NEW.player_id AND p.position = NEW.position)
BEGIN
    SELECT RAISE(ABORT, 'The first player position must match players.position.');
END;

-- The 18 visible attributes (BT.Core.Domain.Attribute). player_attributes (v1) is the Slice projection and is not used here.
CREATE TABLE player_visible_attributes (
    player_id TEXT NOT NULL,
    attribute TEXT NOT NULL CHECK (attribute IN (
        'Passing','Dribbling','Finishing','LongShots','Tackling','Marking','Aerial','Goalkeeping','Pace',
        'Stamina','Strength','Agility','Vision','Positioning','Concentration','Aggression','Leadership','Composure'
    )),
    value     INTEGER NOT NULL CHECK (value BETWEEN 1 AND 99),
    PRIMARY KEY (player_id, attribute),
    FOREIGN KEY (player_id) REFERENCES players(player_id) ON UPDATE RESTRICT ON DELETE CASCADE
) WITHOUT ROWID;

CREATE TABLE player_hidden_attributes (
    player_id TEXT NOT NULL,
    attribute TEXT NOT NULL CHECK (attribute IN ('Potential','InjuryProneness','Adaptability','Loyalty','Professionalism')),
    value     INTEGER NOT NULL CHECK (value BETWEEN 1 AND 99),
    PRIMARY KEY (player_id, attribute),
    FOREIGN KEY (player_id) REFERENCES players(player_id) ON UPDATE RESTRICT ON DELETE CASCADE
) WITHOUT ROWID;

-- A contract without a promised role cannot carry bonuses or a release clause (BT.Core.Domain.Contract).
CREATE TABLE player_contracts (
    player_id         TEXT PRIMARY KEY NOT NULL,
    weekly_wage       INTEGER NOT NULL CHECK (weekly_wage >= 0),
    duration_years    INTEGER NOT NULL CHECK (duration_years BETWEEN 1 AND 5),
    promised_role     TEXT CHECK (promised_role IS NULL OR promised_role IN ('KeyPlayer','RegularStarter','Rotation','Prospect')),
    signing_bonus     INTEGER NOT NULL CHECK (signing_bonus >= 0),
    goal_bonus        INTEGER NOT NULL CHECK (goal_bonus >= 0),
    clean_sheet_bonus INTEGER NOT NULL CHECK (clean_sheet_bonus >= 0),
    release_clause    INTEGER CHECK (release_clause IS NULL OR release_clause >= 0),
    CHECK (promised_role IS NOT NULL OR (signing_bonus = 0 AND goal_bonus = 0 AND clean_sheet_bonus = 0 AND release_clause IS NULL)),
    FOREIGN KEY (player_id) REFERENCES players(player_id) ON UPDATE RESTRICT ON DELETE CASCADE
) WITHOUT ROWID;

-- Squad generation summary kept for reproducibility and reporting (BT.Core.Domain.GeneratedSquad).
CREATE TABLE club_squad_generation (
    club_id                     TEXT PRIMARY KEY NOT NULL,
    formation_id                TEXT NOT NULL CHECK (length(trim(formation_id)) BETWEEN 1 AND 40),
    target_mean_ovr             REAL NOT NULL,
    mean_ovr                    REAL NOT NULL,
    attempts                    INTEGER NOT NULL CHECK (attempts >= 1),
    selected_attempt            INTEGER NOT NULL CHECK (selected_attempt >= 1),
    starter_band_coverage       REAL NOT NULL CHECK (starter_band_coverage BETWEEN 0 AND 1),
    bench_band_coverage         REAL NOT NULL CHECK (bench_band_coverage BETWEEN 0 AND 1),
    used_best_attempt_fallback  INTEGER NOT NULL CHECK (used_best_attempt_fallback IN (0, 1)),
    mean_within_profile         INTEGER NOT NULL CHECK (mean_within_profile IN (0, 1)),
    CHECK (selected_attempt <= attempts),
    FOREIGN KEY (club_id) REFERENCES clubs(club_id) ON UPDATE RESTRICT ON DELETE CASCADE
) WITHOUT ROWID;

CREATE TABLE club_squad_starters (
    club_id   TEXT NOT NULL,
    slot_no   INTEGER NOT NULL CHECK (slot_no BETWEEN 1 AND 11),
    player_id TEXT NOT NULL,
    PRIMARY KEY (club_id, slot_no),
    UNIQUE (club_id, player_id),
    FOREIGN KEY (club_id) REFERENCES club_squad_generation(club_id) ON UPDATE RESTRICT ON DELETE CASCADE,
    FOREIGN KEY (player_id) REFERENCES players(player_id) ON UPDATE RESTRICT ON DELETE CASCADE
) WITHOUT ROWID;

CREATE TRIGGER trg_club_squad_starters_member
BEFORE INSERT ON club_squad_starters
WHEN NOT EXISTS (SELECT 1 FROM players p WHERE p.player_id = NEW.player_id AND p.club_id = NEW.club_id)
BEGIN
    SELECT RAISE(ABORT, 'A starter must belong to the club.');
END;

CREATE TRIGGER trg_club_squad_starters_member_update
BEFORE UPDATE OF club_id, player_id ON club_squad_starters
WHEN NOT EXISTS (SELECT 1 FROM players p WHERE p.player_id = NEW.player_id AND p.club_id = NEW.club_id)
BEGIN
    SELECT RAISE(ABORT, 'A starter must belong to the club.');
END;
