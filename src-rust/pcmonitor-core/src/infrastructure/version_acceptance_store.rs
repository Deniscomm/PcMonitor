use crate::domain::version_acceptance::ReleaseVersion;
use serde::{Deserialize, Serialize};
use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};

static TEMPORARY_FILE_SEQUENCE: AtomicU64 = AtomicU64::new(0);

#[derive(Debug)]
pub(crate) struct VersionAcceptanceStore {
    directory: PathBuf,
}

#[derive(Debug, Deserialize, Serialize)]
struct AcceptanceState {
    accepted: bool,
}

impl VersionAcceptanceStore {
    pub(crate) fn new(directory: impl Into<PathBuf>) -> Self {
        Self {
            directory: directory.into(),
        }
    }

    pub(crate) fn ensure_version_file(&self, version: ReleaseVersion) -> Result<(), String> {
        fs::create_dir_all(&self.directory)
            .map_err(|error| format!("failed to create version acceptance directory: {error}"))?;
        let path = self.state_path(version);
        if !path.exists() {
            self.write_state(&path, false)?;
        }
        Ok(())
    }

    pub(crate) fn accepted_versions(&self) -> Result<Vec<ReleaseVersion>, String> {
        let entries = fs::read_dir(&self.directory)
            .map_err(|error| format!("failed to read version acceptance directory: {error}"))?;
        let mut accepted_versions = Vec::new();

        for entry in entries {
            let entry = entry
                .map_err(|error| format!("failed to read version acceptance entry: {error}"))?;
            if !entry
                .file_type()
                .map_err(|error| format!("failed to inspect version acceptance entry: {error}"))?
                .is_file()
            {
                continue;
            }

            let path = entry.path();
            if path.extension().and_then(|extension| extension.to_str()) != Some("json") {
                continue;
            }

            let Some(file_stem) = path.file_stem().and_then(|value| value.to_str()) else {
                continue;
            };
            let Some(version) = ReleaseVersion::parse(file_stem) else {
                continue;
            };
            if self.read_accepted(&path)? {
                accepted_versions.push(version);
            }
        }

        Ok(accepted_versions)
    }

    pub(crate) fn accept_version(&self, version: ReleaseVersion) -> Result<(), String> {
        fs::create_dir_all(&self.directory)
            .map_err(|error| format!("failed to create version acceptance directory: {error}"))?;
        let path = self.state_path(version);
        if self.read_accepted(&path)? {
            return Ok(());
        }
        self.write_state(&path, true)
    }

    fn state_path(&self, version: ReleaseVersion) -> PathBuf {
        self.directory.join(format!("{version}.json"))
    }

    fn read_accepted(&self, path: &Path) -> Result<bool, String> {
        if !path.exists() {
            return Ok(false);
        }

        let contents = fs::read(path)
            .map_err(|error| format!("failed to read version acceptance state: {error}"))?;
        match serde_json::from_slice::<AcceptanceState>(&contents) {
            Ok(state) => Ok(state.accepted),
            Err(_) => Ok(false),
        }
    }

    fn write_state(&self, path: &Path, accepted: bool) -> Result<(), String> {
        let contents = serde_json::to_vec(&AcceptanceState { accepted })
            .map_err(|error| format!("failed to serialize version acceptance state: {error}"))?;
        let sequence = TEMPORARY_FILE_SEQUENCE.fetch_add(1, Ordering::Relaxed);
        let file_name = path
            .file_name()
            .and_then(|name| name.to_str())
            .ok_or_else(|| "version acceptance path has no valid file name".to_owned())?;
        let temporary_path = self.directory.join(format!(
            ".{file_name}.{}.{}.tmp",
            std::process::id(),
            sequence
        ));

        let result = self.write_temporary_and_replace(&temporary_path, path, &contents);
        if result.is_err() {
            let _ = fs::remove_file(&temporary_path);
        }
        result
    }

    fn write_temporary_and_replace(
        &self,
        temporary_path: &Path,
        destination: &Path,
        contents: &[u8],
    ) -> Result<(), String> {
        let mut file = OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(temporary_path)
            .map_err(|error| format!("failed to create temporary acceptance file: {error}"))?;
        file.write_all(contents)
            .map_err(|error| format!("failed to write version acceptance state: {error}"))?;
        file.sync_all()
            .map_err(|error| format!("failed to flush version acceptance state: {error}"))?;
        drop(file);
        fs::rename(temporary_path, destination)
            .map_err(|error| format!("failed to replace version acceptance state: {error}"))
    }
}
