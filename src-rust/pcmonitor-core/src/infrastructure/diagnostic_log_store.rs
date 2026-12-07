use crate::domain::diagnostic_log::{is_expired, parse_log_timestamp_millis, RETENTION_MILLIS};
use std::collections::VecDeque;
use std::fs::{self, File, OpenOptions};
use std::io::{BufWriter, Write};
use std::path::{Path, PathBuf};

const FLUSH_INTERVAL_MILLIS: i64 = 30_000;
const RETENTION_SWEEP_INTERVAL_MILLIS: i64 = 24 * 60 * 60 * 1_000;
const RECENT_LINE_LIMIT: usize = 64;

#[derive(Debug, Clone)]
pub(crate) struct DiagnosticLogConfig {
    pub(crate) log_path: PathBuf,
    pub(crate) fatal_path: PathBuf,
    pub(crate) session_path: PathBuf,
    pub(crate) fatal_marker_path: PathBuf,
    pub(crate) session_id: String,
    pub(crate) session_marker: String,
    pub(crate) now_millis: i64,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) struct DiagnosticLogInitialization {
    pub(crate) removed_entries: usize,
    pub(crate) previous_session: PreviousSession,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) enum PreviousSession {
    None,
    Unclean,
    Fatal,
}

#[derive(Debug)]
pub(crate) struct DiagnosticLogStore {
    log_path: PathBuf,
    fatal_path: PathBuf,
    session_path: PathBuf,
    fatal_marker_path: PathBuf,
    session_id: String,
    writer: Option<BufWriter<File>>,
    recent_lines: VecDeque<String>,
    has_pending_writes: bool,
    last_flush_millis: i64,
    next_retention_sweep_millis: i64,
}

impl DiagnosticLogStore {
    pub(crate) fn initialize(
        config: DiagnosticLogConfig,
    ) -> Result<(Self, DiagnosticLogInitialization), String> {
        if let Some(parent) = config.log_path.parent() {
            fs::create_dir_all(parent).map_err(|error| error.to_string())?;
        }

        let previous_session = previous_session(&config.session_path, &config.fatal_marker_path)?;
        let removed_entries = prune_expired(&config.log_path, config.now_millis)?;
        let writer = open_writer(&config.log_path).map_err(|error| error.to_string())?;
        write_marker(&config.session_path, &config.session_marker)
            .map_err(|error| error.to_string())?;

        Ok((
            Self {
                log_path: config.log_path,
                fatal_path: config.fatal_path,
                session_path: config.session_path,
                fatal_marker_path: config.fatal_marker_path,
                session_id: config.session_id,
                writer: Some(writer),
                recent_lines: VecDeque::new(),
                has_pending_writes: false,
                last_flush_millis: config.now_millis,
                next_retention_sweep_millis: config
                    .now_millis
                    .saturating_add(RETENTION_SWEEP_INTERVAL_MILLIS),
            },
            DiagnosticLogInitialization {
                removed_entries,
                previous_session,
            },
        ))
    }

    pub(crate) fn append(&mut self, line: &str, now_millis: i64) -> Result<usize, String> {
        let removed_entries = if now_millis >= self.next_retention_sweep_millis {
            self.run_retention_sweep(now_millis)?
        } else {
            0
        };

        let writer = self
            .writer
            .as_mut()
            .ok_or_else(|| "diagnostic log writer is closed".to_owned())?;
        writer
            .write_all(line.as_bytes())
            .and_then(|()| writer.write_all(b"\n"))
            .map_err(|error| error.to_string())?;
        self.has_pending_writes = true;
        self.recent_lines.push_back(line.to_owned());
        while self.recent_lines.len() > RECENT_LINE_LIMIT {
            self.recent_lines.pop_front();
        }

        if now_millis.saturating_sub(self.last_flush_millis) >= FLUSH_INTERVAL_MILLIS {
            self.flush(false, now_millis)?;
        }

        Ok(removed_entries)
    }

    pub(crate) fn flush(&mut self, durable: bool, now_millis: i64) -> Result<(), String> {
        if !self.has_pending_writes {
            return Ok(());
        }

        let writer = self
            .writer
            .as_mut()
            .ok_or_else(|| "diagnostic log writer is closed".to_owned())?;
        writer.flush().map_err(|error| error.to_string())?;
        if durable {
            writer
                .get_ref()
                .sync_all()
                .map_err(|error| error.to_string())?;
        }
        self.has_pending_writes = false;
        self.last_flush_millis = now_millis;
        Ok(())
    }

    pub(crate) fn write_fatal_snapshot(
        &mut self,
        header: &str,
        now_millis: i64,
    ) -> Result<(), String> {
        self.flush(true, now_millis)?;
        let mut snapshot = File::create(&self.fatal_path).map_err(|error| error.to_string())?;
        writeln!(snapshot, "{header}").map_err(|error| error.to_string())?;
        for line in &self.recent_lines {
            writeln!(snapshot, "{line}").map_err(|error| error.to_string())?;
        }
        snapshot.sync_all().map_err(|error| error.to_string())?;
        write_marker(&self.fatal_marker_path, &self.session_id).map_err(|error| error.to_string())
    }

    pub(crate) fn end_session(
        &mut self,
        line: Option<&str>,
        now_millis: i64,
    ) -> Result<(), String> {
        let fatal_recorded = current_session_is_fatal(&self.fatal_marker_path, &self.session_id)?;
        if !fatal_recorded {
            if let Some(line) = line {
                let writer = self
                    .writer
                    .as_mut()
                    .ok_or_else(|| "diagnostic log writer is closed".to_owned())?;
                writer
                    .write_all(line.as_bytes())
                    .and_then(|()| writer.write_all(b"\n"))
                    .map_err(|error| error.to_string())?;
                self.has_pending_writes = true;
                self.recent_lines.push_back(line.to_owned());
                while self.recent_lines.len() > RECENT_LINE_LIMIT {
                    self.recent_lines.pop_front();
                }
            }
        }

        self.flush(true, now_millis)?;
        self.writer = None;
        if !fatal_recorded && self.session_path.exists() {
            fs::remove_file(&self.session_path).map_err(|error| error.to_string())?;
        }
        Ok(())
    }

    pub(crate) fn close(&mut self, now_millis: i64) -> Result<(), String> {
        self.flush(false, now_millis)?;
        self.writer = None;
        Ok(())
    }

    fn run_retention_sweep(&mut self, now_millis: i64) -> Result<usize, String> {
        self.flush(false, now_millis)?;
        self.writer = None;
        let removed = prune_expired(&self.log_path, now_millis);
        let reopened = open_writer(&self.log_path).map_err(|error| error.to_string());
        self.writer = reopened.ok();
        self.next_retention_sweep_millis =
            now_millis.saturating_add(RETENTION_SWEEP_INTERVAL_MILLIS);
        match (removed, self.writer.is_some()) {
            (Ok(count), true) => Ok(count),
            (Err(error), _) => Err(error),
            (Ok(_), false) => {
                Err("failed to reopen diagnostic log after retention sweep".to_owned())
            }
        }
    }
}

fn open_writer(path: &Path) -> std::io::Result<BufWriter<File>> {
    OpenOptions::new()
        .create(true)
        .append(true)
        .open(path)
        .map(|file| BufWriter::with_capacity(4_096, file))
}

fn previous_session(
    session_path: &Path,
    fatal_marker_path: &Path,
) -> Result<PreviousSession, String> {
    if !session_path.exists() {
        return Ok(PreviousSession::None);
    }

    let contents = fs::read_to_string(session_path).map_err(|error| error.to_string())?;
    let session_id = contents.split('\t').next().unwrap_or_default().trim();
    if session_id.is_empty() {
        return Ok(PreviousSession::None);
    }

    let fatal_id = if fatal_marker_path.exists() {
        fs::read_to_string(fatal_marker_path)
            .map_err(|error| error.to_string())?
            .trim()
            .to_owned()
    } else {
        String::new()
    };

    Ok(if fatal_id == session_id {
        PreviousSession::Fatal
    } else {
        PreviousSession::Unclean
    })
}

fn current_session_is_fatal(path: &Path, session_id: &str) -> Result<bool, String> {
    if !path.exists() {
        return Ok(false);
    }
    let marker = fs::read_to_string(path).map_err(|error| error.to_string())?;
    Ok(marker.trim() == session_id)
}

fn write_marker(path: &Path, contents: &str) -> std::io::Result<()> {
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent)?;
    }
    let mut marker = File::create(path)?;
    marker.write_all(contents.as_bytes())?;
    marker.sync_all()
}

fn prune_expired(path: &Path, now_millis: i64) -> Result<usize, String> {
    if !path.exists() {
        return Ok(0);
    }

    let content = fs::read_to_string(path).map_err(|error| error.to_string())?;
    let cutoff = now_millis.saturating_sub(RETENTION_MILLIS);
    let lines = content.lines().collect::<Vec<_>>();
    let retained = lines
        .iter()
        .copied()
        .filter(|line| !is_expired(parse_log_timestamp_millis(line), cutoff))
        .collect::<Vec<_>>();
    let removed = lines.len().saturating_sub(retained.len());
    if removed == 0 {
        return Ok(0);
    }

    let mut temporary_path = path.as_os_str().to_os_string();
    temporary_path.push(".tmp");
    let temporary_path = PathBuf::from(temporary_path);
    let rewrite_result = (|| {
        let mut temporary = File::create(&temporary_path)?;
        for line in retained {
            temporary.write_all(line.as_bytes())?;
            temporary.write_all(b"\n")?;
        }
        temporary.sync_all()?;
        fs::rename(&temporary_path, path)
    })();
    if let Err(error) = rewrite_result {
        let _ = fs::remove_file(&temporary_path);
        return Err(error.to_string());
    }

    Ok(removed)
}

#[cfg(test)]
mod tests {
    use super::{DiagnosticLogConfig, DiagnosticLogStore, PreviousSession};
    use crate::domain::diagnostic_log::parse_log_timestamp_millis;
    use std::fs;
    use std::path::Path;
    use std::time::{SystemTime, UNIX_EPOCH};

    fn test_directory(label: &str) -> std::path::PathBuf {
        let nonce = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map(|duration| duration.as_nanos())
            .unwrap_or_default();
        let path = std::env::temp_dir().join(format!(
            "pcmonitor-diagnostic-log-{label}-{}-{nonce}",
            std::process::id()
        ));
        fs::create_dir_all(&path).expect("test directory should be created");
        path
    }

    fn config(directory: &Path, session_id: &str, now_millis: i64) -> DiagnosticLogConfig {
        DiagnosticLogConfig {
            log_path: directory.join("log.txt"),
            fatal_path: directory.join("fatal.log"),
            session_path: directory.join("session.active"),
            fatal_marker_path: directory.join("session.fatal"),
            session_id: session_id.to_owned(),
            session_marker: format!("{session_id}\t2026-12-04T12:00:00Z\t42"),
            now_millis,
        }
    }

    fn timestamp(value: &str) -> i64 {
        parse_log_timestamp_millis(value).expect("test timestamp should parse")
    }

    #[test]
    fn initialization_prunes_only_entries_older_than_three_days() {
        let directory = test_directory("retention");
        let now = timestamp("2026-12-04 15:00:00 +03:00");
        let expired = "2026-12-01 14:59:59 +03:00 [INFO] EN: expired";
        let boundary = "2026-12-01 15:00:00 +03:00 [INFO] EN: boundary";
        fs::write(
            directory.join("log.txt"),
            format!("{expired}\n{boundary}\n"),
        )
        .expect("initial log should be written");

        let (mut store, result) =
            DiagnosticLogStore::initialize(config(&directory, "current", now))
                .expect("store should initialize");
        assert_eq!(result.removed_entries, 1);
        assert_eq!(result.previous_session, PreviousSession::None);
        assert_eq!(
            fs::read_to_string(directory.join("log.txt")).expect("pruned log should be readable"),
            format!("{boundary}\n")
        );
        store
            .end_session(None, now)
            .expect("session should close cleanly");
        assert!(!directory.join("session.active").exists());
        fs::remove_dir_all(directory).expect("test files should be removed");
    }

    #[test]
    fn fatal_snapshot_is_durable_and_preserves_the_crash_marker() {
        let directory = test_directory("fatal");
        let now = timestamp("2026-12-04 15:00:00 +03:00");
        let (mut store, _) = DiagnosticLogStore::initialize(config(&directory, "session-a", now))
            .expect("store should initialize");
        let line = "2026-12-04 15:00:00 +03:00 [ERROR] EN: Disk error | RU: Ошибка диска";
        store.append(line, now).expect("line should append");
        store
            .write_fatal_snapshot("--- Fatal snapshot test ---", now + 1)
            .expect("fatal snapshot should be written");

        let snapshot = fs::read_to_string(directory.join("fatal.log"))
            .expect("fatal snapshot should be readable");
        assert!(snapshot.contains("--- Fatal snapshot test ---"));
        assert!(snapshot.contains("RU: Ошибка диска"));
        assert_eq!(
            fs::read_to_string(directory.join("session.fatal")).expect("fatal marker should exist"),
            "session-a"
        );
        store
            .end_session(Some("normal stop should be suppressed"), now + 2)
            .expect("fatal session should close without removing its marker");
        assert!(directory.join("session.active").exists());
        let log = fs::read_to_string(directory.join("log.txt")).expect("log should be readable");
        assert!(!log.contains("normal stop should be suppressed"));

        let (mut next_store, result) =
            DiagnosticLogStore::initialize(config(&directory, "session-b", now + 3))
                .expect("next session should initialize");
        assert_eq!(result.previous_session, PreviousSession::Fatal);
        next_store
            .end_session(None, now + 4)
            .expect("next session should close");
        fs::remove_dir_all(directory).expect("test files should be removed");
    }

    #[test]
    fn stale_active_marker_is_reported_as_an_unclean_session() {
        let directory = test_directory("unclean");
        let now = timestamp("2026-12-04 15:00:00 +03:00");
        fs::write(
            directory.join("session.active"),
            "old-session\t2026-12-04T12:00:00Z\t7",
        )
        .expect("previous marker should be written");

        let (mut store, result) =
            DiagnosticLogStore::initialize(config(&directory, "current-session", now))
                .expect("store should initialize");
        assert_eq!(result.previous_session, PreviousSession::Unclean);
        store
            .end_session(None, now)
            .expect("session should close cleanly");
        fs::remove_dir_all(directory).expect("test files should be removed");
    }
}
