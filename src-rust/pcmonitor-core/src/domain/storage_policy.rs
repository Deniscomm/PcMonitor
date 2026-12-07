use crate::domain::text::contains_ascii_case_insensitive;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i32)]
pub(crate) enum DetectedStorageKind {
    Nvme = 1,
    Sata = 2,
    Hdd = 3,
    Other = 5,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i32)]
pub(crate) enum TestComponentStorageKind {
    Nvme = 0,
    Hdd = 1,
    Sata = 2,
}

pub(crate) fn detect_kind(bus_type: &str, model: &str) -> DetectedStorageKind {
    if contains_ascii_case_insensitive(bus_type, "NVMe") {
        DetectedStorageKind::Nvme
    } else if contains_ascii_case_insensitive(bus_type, "USB") {
        DetectedStorageKind::Other
    } else if contains_ascii_case_insensitive(bus_type, "SATA")
        || contains_ascii_case_insensitive(bus_type, "ATA")
    {
        if contains_ascii_case_insensitive(model, "SSD") {
            DetectedStorageKind::Sata
        } else {
            DetectedStorageKind::Hdd
        }
    } else {
        DetectedStorageKind::Other
    }
}

pub(crate) fn classify_test_component(
    model: &str,
    interface_type: &str,
    media_type: &str,
    size_gb: f64,
) -> TestComponentStorageKind {
    if contains_ascii_case_insensitive(model, "NVMe") {
        TestComponentStorageKind::Nvme
    } else if contains_ascii_case_insensitive(media_type, "Removable")
        || contains_ascii_case_insensitive(interface_type, "USB")
    {
        TestComponentStorageKind::Sata
    } else if contains_ascii_case_insensitive(media_type, "Fixed")
        && !contains_ascii_case_insensitive(model, "SSD")
        && size_gb > 0.0
    {
        TestComponentStorageKind::Hdd
    } else {
        TestComponentStorageKind::Sata
    }
}

pub(crate) fn used_percent(size_gb: f64, free_gb: f64) -> f64 {
    if size_gb > 0.0 {
        (size_gb - free_gb) / size_gb * 100.0
    } else {
        0.0
    }
}

pub(crate) fn disk_is_unhealthy(health_status: &str, read_errors: f64, write_errors: f64) -> bool {
    let healthy = health_status.is_empty()
        || health_status == "0"
        || contains_ascii_case_insensitive(health_status, "Healthy");

    !healthy || read_errors > 0.0 || write_errors > 0.0
}

#[cfg(test)]
mod tests {
    use super::{
        classify_test_component, detect_kind, disk_is_unhealthy, used_percent, DetectedStorageKind,
        TestComponentStorageKind,
    };

    #[test]
    fn detects_storage_kind_with_the_existing_precedence() {
        assert_eq!(
            detect_kind("NVMe USB", "SATA SSD"),
            DetectedStorageKind::Nvme
        );
        assert_eq!(
            detect_kind("USB", "portable SSD"),
            DetectedStorageKind::Other
        );
        assert_eq!(
            detect_kind("SATA", "consumer SSD"),
            DetectedStorageKind::Sata
        );
        assert_eq!(detect_kind("ATA", "hard disk"), DetectedStorageKind::Hdd);
        assert_eq!(detect_kind("SCSI", "SSD"), DetectedStorageKind::Other);
    }

    #[test]
    fn storage_kind_detection_is_ascii_case_insensitive() {
        assert_eq!(detect_kind("nvme", ""), DetectedStorageKind::Nvme);
        assert_eq!(detect_kind("sAtA", "sSd"), DetectedStorageKind::Sata);
    }

    #[test]
    fn test_component_storage_classification_preserves_precedence() {
        assert_eq!(
            classify_test_component("Fast NVMe", "USB", "Removable", 1.0),
            TestComponentStorageKind::Nvme
        );
        assert_eq!(
            classify_test_component("Portable", "USB", "Removable", 100.0),
            TestComponentStorageKind::Sata
        );
        assert_eq!(
            classify_test_component("SSD", "SCSI", "Fixed", 100.0),
            TestComponentStorageKind::Sata
        );
        assert_eq!(
            classify_test_component("Disk", "SCSI", "Fixed", 100.0),
            TestComponentStorageKind::Hdd
        );
        assert_eq!(
            classify_test_component("Disk", "SCSI", "Fixed", 0.0),
            TestComponentStorageKind::Sata
        );
    }

    #[test]
    fn used_percent_matches_the_existing_volume_formula() {
        assert_eq!(used_percent(100.0, 25.0), 75.0);
        assert_eq!(used_percent(0.0, 0.0), 0.0);
        assert_eq!(used_percent(-10.0, 5.0), 0.0);
        assert_eq!(used_percent(100.0, 120.0), -20.0);
        assert!(used_percent(100.0, f64::NAN).is_nan());
        assert_eq!(used_percent(f64::NAN, 20.0), 0.0);
    }

    #[test]
    fn disk_health_policy_preserves_status_and_error_boundaries() {
        assert!(!disk_is_unhealthy("", 0.0, 0.0));
        assert!(!disk_is_unhealthy("0", 0.0, 0.0));
        assert!(!disk_is_unhealthy("hEaLtHy", 0.0, 0.0));
        assert!(disk_is_unhealthy("Degraded", 0.0, 0.0));
        assert!(disk_is_unhealthy("", 0.1, 0.0));
        assert!(disk_is_unhealthy("0", 0.0, 0.1));
        assert!(!disk_is_unhealthy("Healthy", -1.0, f64::NAN));
    }
}
