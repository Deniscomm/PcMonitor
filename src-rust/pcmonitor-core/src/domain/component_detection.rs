use crate::domain::text::contains_ascii_case_insensitive;

const NPU_DEVICE_MARKERS: [&str; 6] = ["npu", "neural", "ai boost", "ryzen ai", "hexagon", "vpu"];
const CPU_NPU_MARKERS: [&str; 2] = ["core ultra", "ryzen ai"];

pub(crate) fn is_npu_device_name(name: &str) -> bool {
    NPU_DEVICE_MARKERS
        .iter()
        .any(|marker| contains_ascii_case_insensitive(name, marker))
}

pub(crate) fn cpu_suggests_integrated_npu(name: &str) -> bool {
    CPU_NPU_MARKERS
        .iter()
        .any(|marker| contains_ascii_case_insensitive(name, marker))
}

#[cfg(test)]
mod tests {
    use super::{cpu_suggests_integrated_npu, is_npu_device_name};

    #[test]
    fn device_name_detection_preserves_supported_markers() {
        for name in [
            "Intel AI Boost",
            "Qualcomm Hexagon",
            "AMD Ryzen AI Engine",
            "NPU Compute Device",
            "Neural Processing Unit",
            "VPU Device",
        ] {
            assert!(is_npu_device_name(name), "did not match {name:?}");
        }
        assert!(!is_npu_device_name("Intel Core i7"));
    }

    #[test]
    fn cpu_name_detection_preserves_integrated_npu_fallback_markers() {
        assert!(cpu_suggests_integrated_npu("Intel Core Ultra 7"));
        assert!(cpu_suggests_integrated_npu("AMD Ryzen AI 9"));
        assert!(!cpu_suggests_integrated_npu("Intel Core i7"));
    }
}
