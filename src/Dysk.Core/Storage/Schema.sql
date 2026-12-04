CREATE TABLE IF NOT EXISTS exe (
  id   INTEGER PRIMARY KEY,
  path TEXT NOT NULL UNIQUE COLLATE NOCASE
);

-- minute = unix seconds of minute start
CREATE TABLE IF NOT EXISTS minute_io (
  minute INTEGER NOT NULL,
  exe_id INTEGER NOT NULL REFERENCES exe(id),
  lr     INTEGER NOT NULL,
  lw     INTEGER NOT NULL,
  PRIMARY KEY (minute, exe_id)
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS ix_minute_io_exe ON minute_io(exe_id, minute);

-- hour = unix seconds of hour start; top 10 files by write bytes per exe/hour
CREATE TABLE IF NOT EXISTS hour_files (
  hour   INTEGER NOT NULL,
  exe_id INTEGER NOT NULL REFERENCES exe(id),
  file   TEXT NOT NULL,
  bytes  INTEGER NOT NULL,
  PRIMARY KEY (hour, exe_id, file)
) WITHOUT ROWID;

CREATE TABLE IF NOT EXISTS alert (
  id        INTEGER PRIMARY KEY,
  at        INTEGER NOT NULL,
  rule_id   TEXT NOT NULL,
  rule_name TEXT NOT NULL,
  exe_path  TEXT NOT NULL,
  action    TEXT NOT NULL,
  reason    TEXT NOT NULL,
  result    TEXT
);
CREATE INDEX IF NOT EXISTS ix_alert_at ON alert(at);

CREATE TABLE IF NOT EXISTS drive_wear (
  at       INTEGER NOT NULL,
  drive_id TEXT NOT NULL,
  model    TEXT NOT NULL,
  tb       REAL NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_drive_wear ON drive_wear(drive_id, at);
