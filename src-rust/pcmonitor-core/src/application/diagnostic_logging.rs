use crate::infrastructure::diagnostic_log_store::{
    DiagnosticLogConfig, DiagnosticLogInitialization, DiagnosticLogStore,
};
use std::sync::{Mutex, MutexGuard, OnceLock};

static LOG_STORE: OnceLock<Mutex<Option<DiagnosticLogStore>>> = OnceLock::new();

fn store_slot() -> &'static Mutex<Option<DiagnosticLogStore>> {
    LOG_STORE.get_or_init(|| Mutex::new(None))
}

fn lock_store() -> Result<MutexGuard<'static, Option<DiagnosticLogStore>>, String> {
    store_slot()
        .lock()
        .map_err(|_| "diagnostic log store lock is poisoned".to_owned())
}

pub(crate) fn initialize(
    config: DiagnosticLogConfig,
) -> Result<DiagnosticLogInitialization, String> {
    let now_millis = config.now_millis;
    let mut store = lock_store()?;
    if let Some(previous) = store.as_mut() {
        previous.close(now_millis)?;
    }
    let (next_store, result) = DiagnosticLogStore::initialize(config)?;
    *store = Some(next_store);
    Ok(result)
}

pub(crate) fn append(line: &str, now_millis: i64) -> Result<usize, String> {
    let mut store = lock_store()?;
    store
        .as_mut()
        .ok_or_else(|| "diagnostic log store is not initialized".to_owned())?
        .append(line, now_millis)
}

pub(crate) fn flush(durable: bool, now_millis: i64) -> Result<(), String> {
    let mut store = lock_store()?;
    store
        .as_mut()
        .ok_or_else(|| "diagnostic log store is not initialized".to_owned())?
        .flush(durable, now_millis)
}

pub(crate) fn write_fatal_snapshot(header: &str, now_millis: i64) -> Result<(), String> {
    let mut store = lock_store()?;
    store
        .as_mut()
        .ok_or_else(|| "diagnostic log store is not initialized".to_owned())?
        .write_fatal_snapshot(header, now_millis)
}

pub(crate) fn end_session(line: Option<&str>, now_millis: i64) -> Result<(), String> {
    let mut store = lock_store()?;
    let current = store
        .as_mut()
        .ok_or_else(|| "diagnostic log store is not initialized".to_owned())?;
    current.end_session(line, now_millis)?;
    *store = None;
    Ok(())
}

pub(crate) fn close(now_millis: i64) -> Result<(), String> {
    let mut store = lock_store()?;
    if let Some(current) = store.as_mut() {
        current.close(now_millis)?;
    }
    *store = None;
    Ok(())
}
