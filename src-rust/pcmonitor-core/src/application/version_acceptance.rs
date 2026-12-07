use crate::domain::version_acceptance::{should_show_indicator as should_show, ReleaseVersion};
use crate::infrastructure::version_acceptance_store::VersionAcceptanceStore;
use std::path::Path;

pub(crate) fn should_show_indicator(directory: &Path, version: &str) -> Result<bool, String> {
    let current_version = ReleaseVersion::parse(version)
        .ok_or_else(|| format!("invalid application version: {version}"))?;
    let store = VersionAcceptanceStore::new(directory);
    store
        .ensure_version_file(current_version)
        .map_err(|error| format!("could not initialize update acceptance state: {error}"))?;
    let accepted_versions = store
        .accepted_versions()
        .map_err(|error| format!("could not load accepted update versions: {error}"))?;
    Ok(should_show(current_version, &accepted_versions))
}

pub(crate) fn accept_current_version(directory: &Path, version: &str) -> Result<(), String> {
    let current_version = ReleaseVersion::parse(version)
        .ok_or_else(|| format!("invalid application version: {version}"))?;
    let store = VersionAcceptanceStore::new(directory);
    store
        .accept_version(current_version)
        .map_err(|error| format!("could not accept current update version: {error}"))
}

#[cfg(test)]
mod tests {
    use super::{accept_current_version, should_show_indicator};
    use std::fs;
    use std::path::PathBuf;
    use std::time::{SystemTime, UNIX_EPOCH};

    fn test_directory() -> PathBuf {
        let nonce = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map(|duration| duration.as_nanos())
            .unwrap_or_default();
        std::env::temp_dir().join(format!(
            "pcmonitor-accepted-version-{}-{nonce}",
            std::process::id()
        ))
    }

    #[test]
    fn acceptance_is_shared_across_versions_with_newer_versions_taking_precedence() {
        let directory = test_directory();
        assert!(should_show_indicator(&directory, "1.0.1").expect("initial state should load"));
        accept_current_version(&directory, "1.0.1").expect("current version should be accepted");
        assert!(!should_show_indicator(&directory, "1.0.1").expect("accepted state should load"));
        assert!(should_show_indicator(&directory, "1.0.2").expect("newer version should be unseen"));

        accept_current_version(&directory, "1.0.2").expect("newer version should be accepted");
        assert!(!should_show_indicator(&directory, "1.0.1")
            .expect("newer acceptance should apply to older versions"));
        assert!(should_show_indicator(&directory, "1.0.3")
            .expect("older acceptance should not apply to newer versions"));

        fs::remove_dir_all(directory).expect("test state should be removed");
    }
}
