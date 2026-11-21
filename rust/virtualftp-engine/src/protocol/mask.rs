pub const REDACTED_VALUE: &str = "***REDACTED***";

pub fn format_command_for_log(verb: &str, arg: Option<&str>) -> String {
    let upper = verb.to_ascii_uppercase();
    if upper == "PASS" {
        return format!("PASS {REDACTED_VALUE}");
    }

    match arg {
        Some(a) if !a.is_empty() => format!("{upper} {a}"),
        _ => upper,
    }
}

pub fn redact_sensitive(_value: &str) -> &'static str {
    REDACTED_VALUE
}
