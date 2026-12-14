//! Presentation mode is independent of either execution lifecycle.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum BacktestMode {
    #[default]
    Research,
    Application,
}
impl BacktestMode {
    pub fn label(self) -> &'static str {
        match self {
            Self::Research => "Research Backtest",
            Self::Application => "Application Backtest",
        }
    }
}

/// Application always submits exactly one selected CME value date.
pub fn application_dates(day: &str) -> Result<(String, String), String> {
    let parsed = chrono::NaiveDate::parse_from_str(day, "%Y-%m-%d")
        .map_err(|_| "Select a valid CME trading day (YYYY-MM-DD).")?;
    if parsed.format("%Y-%m-%d").to_string() != day {
        return Err("Select a canonical CME trading day.".into());
    }
    Ok((day.into(), day.into()))
}

/// Dedicated Backtesting windows reserve their workspace for Research/Application.
/// Development keeps its ordinary toolbar and operational side panels.
pub fn dedicated_shell(backtesting_mode: bool, isolated_shell: bool) -> bool {
    backtesting_mode && isolated_shell
}
