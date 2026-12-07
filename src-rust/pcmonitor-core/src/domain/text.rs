pub(crate) fn contains_ascii_case_insensitive(value: &str, needle: &str) -> bool {
    if needle.is_empty() {
        return true;
    }

    value
        .as_bytes()
        .windows(needle.len())
        .any(|segment| segment.eq_ignore_ascii_case(needle.as_bytes()))
}

#[cfg(test)]
mod tests {
    use super::contains_ascii_case_insensitive;

    #[test]
    fn ascii_case_insensitive_match_handles_empty_and_utf8_context() {
        assert!(contains_ascii_case_insensitive(
            "Intel Core Ultra 7",
            "core ultra"
        ));
        assert!(contains_ascii_case_insensitive("NVIDIA GPU", "gpu"));
        assert!(contains_ascii_case_insensitive("设备 NPU", "npu"));
        assert!(contains_ascii_case_insensitive("anything", ""));
        assert!(!contains_ascii_case_insensitive("Intel Core i7", "npu"));
    }
}
