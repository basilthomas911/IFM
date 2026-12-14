//! Separate Research simulation display contracts. No Application client or accepted-fill types.
use eframe::egui;
use serde::{Deserialize, Serialize};
use serde_json::Value;
use std::{collections::BTreeMap, sync::Arc};
pub mod transport;
const MAX_ITEMS: usize = 65_536;
const MAX_POSITIONS: usize = 16_384;
#[derive(Clone, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct Identity {
    pub run_id: String,
    pub generation: i64,
    pub source_sha256: String,
    pub configuration_sha256: String,
    pub engine_sha256: String,
}
#[derive(Clone, Debug, Deserialize, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct Metric {
    pub value: Option<String>,
    pub unit: String,
    pub basis: String,
    pub unavailable_reason: Option<String>,
}
impl Metric {
    pub fn display(&self) -> String {
        self.value
            .as_ref()
            .map(|v| format!("{v} {}", self.unit))
            .unwrap_or_else(|| {
                format!(
                    "Unavailable — {}",
                    self.unavailable_reason
                        .as_deref()
                        .unwrap_or("Not published")
                )
            })
    }
}
#[derive(Clone, Debug, Deserialize, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct PricePoint {
    pub time_ns: i64,
    pub price: Value,
    pub contract: String,
}
#[derive(Clone, Debug, Deserialize, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct EquityPoint {
    pub time_ns: i64,
    pub closed_equity_usd: Value,
    pub marked_equity_usd: Value,
    pub drawdown_usd: Value,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub closed_pnl_usd: Option<Value>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub marked_pnl_usd: Option<Value>,
}
#[derive(Clone, Debug, Deserialize, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct Marker {
    pub time_ns: i64,
    pub price: Value,
    pub kind: String,
    pub position_id: String,
    pub policy: String,
}
#[derive(Clone, Debug, Deserialize, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct Fill {
    pub fill_id: String,
    pub position_id: String,
    pub policy: String,
    pub contract: String,
    pub direction: i32,
    pub kind: String,
    pub quantity: Value,
    pub time_ns: i64,
    pub value_date: String,
    pub price: Value,
    pub commission_usd: Value,
    #[serde(default)]
    pub modeled_slippage_usd: Value,
    pub context: Option<Value>,
}
#[derive(Clone, Debug, Deserialize, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct Position {
    pub position_id: String,
    pub policy: String,
    pub contract: String,
    pub direction: i32,
    pub quantity: Value,
    pub open_quantity: Value,
    pub entry_ns: i64,
    pub exit_ns: Option<i64>,
    pub entry_price: Value,
    pub exit_price: Option<Value>,
    pub fees_usd: Value,
    pub modeled_slippage_usd: Value,
    pub gross_usd: Value,
    pub net_usd: Value,
    pub unrealized_usd: Value,
    pub status: String,
    pub outcome: Option<String>,
    pub context: Option<Value>,
    #[serde(default)]
    pub fills: Vec<Fill>,
}
#[derive(Clone, Debug, Deserialize, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct Snapshot {
    pub version: i32,
    pub mode: String,
    pub run_id: String,
    pub generation: i64,
    pub sequence: i64,
    pub status: String,
    pub requested_start: String,
    pub requested_end: String,
    pub through_ns: i64,
    pub identity: Identity,
    pub execution: Value,
    #[serde(default)]
    pub period_metrics: BTreeMap<String, BTreeMap<String, Metric>>,
    #[serde(default)]
    pub strategy_metrics: BTreeMap<String, BTreeMap<String, Metric>>,
    pub metrics: BTreeMap<String, Metric>,
    pub price_points: Vec<PricePoint>,
    pub equity_points: Vec<EquityPoint>,
    pub markers: Vec<Marker>,
    pub positions: Vec<Position>,
    pub daily_equity: Vec<Value>,
    pub coverage: Vec<String>,
    pub failure: Option<String>,
}
impl Snapshot {
    pub fn decode(bytes: &[u8]) -> Result<Self, String> {
        if bytes.is_empty() || bytes.len() > transport::MAX_SNAPSHOT_BYTES {
            return Err("Research snapshot exceeds bounded display size.".into());
        }
        let value: Self =
            serde_json::from_slice(bytes).map_err(|_| "Invalid versioned Research snapshot.")?;
        let hash = |v: &str| v.len() == 64 && v.bytes().all(|b| b.is_ascii_hexdigit());
        if value.version != 1
            || value.mode != "Research"
            || uuid::Uuid::parse_str(&value.run_id).is_err()
            || value.generation <= 0
            || value.sequence < 0
            || value.identity.run_id != value.run_id
            || value.identity.generation != value.generation
            || !hash(&value.identity.source_sha256)
            || !hash(&value.identity.configuration_sha256)
            || !hash(&value.identity.engine_sha256)
            || !matches!(
                value.status.as_str(),
                "Preparing" | "Running" | "Completed" | "Stopped" | "Failed"
            )
            || value.price_points.len() > MAX_ITEMS
            || value.equity_points.len() > MAX_ITEMS
            || value.markers.len() > MAX_ITEMS
            || value.positions.len() > MAX_POSITIONS
            || value.metrics.len() > 128
            || value.coverage.len() > 512
            || value.daily_equity.len() > 4096
            || value
                .markers
                .iter()
                .map(|marker| marker.kind.as_str())
                .collect::<std::collections::BTreeSet<_>>()
                .len()
                > 64
            || value.positions.iter().map(|p| p.fills.len()).sum::<usize>() > MAX_ITEMS
            || value
                .positions
                .iter()
                .map(|p| p.position_id.as_str())
                .collect::<std::collections::BTreeSet<_>>()
                .len()
                != value.positions.len()
            || value.positions.iter().any(|p| {
                !matches!(p.status.as_str(), "Open" | "PartiallyClosed" | "Closed")
                    || !matches!(p.direction, -1 | 1)
                    || p.position_id.is_empty()
            })
        {
            return Err(
                "Research snapshot has invalid scope or exceeds bounded display limits.".into(),
            );
        }
        let date = |s: &str| {
            chrono::NaiveDate::parse_from_str(s, "%Y-%m-%d").map_err(|_| "Invalid Research date.")
        };
        if date(&value.requested_start)? > date(&value.requested_end)? {
            return Err("Invalid Research range.".into());
        }
        if value
            .price_points
            .iter()
            .any(|p| p.time_ns > value.through_ns || !p.price.is_number())
            || value.equity_points.iter().any(|p| {
                p.time_ns > value.through_ns
                    || !p.closed_equity_usd.is_number()
                    || !p.marked_equity_usd.is_number()
                    || !p.drawdown_usd.is_number()
            })
            || value
                .markers
                .iter()
                .any(|p| p.time_ns > value.through_ns || !p.price.is_number())
            || value.positions.iter().any(|p| {
                p.entry_ns > value.through_ns
                    || p.exit_ns.is_some_and(|at| at > value.through_ns)
                    || p.fills.iter().any(|fill| fill.time_ns > value.through_ns)
            })
        {
            return Err("Research display contains future or invalid source values.".into());
        }
        Ok(value)
    }
}
#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct DayChart {
    pub version: i32,
    pub mode: String,
    pub identity: Identity,
    pub value_date: String,
    pub price_points: Vec<PricePoint>,
    pub equity_points: Vec<EquityPoint>,
    pub markers: Vec<Marker>,
    #[serde(default)]
    pub coverage: Vec<String>,
    #[serde(default)]
    pub metrics: BTreeMap<String, Metric>,
}
impl DayChart {
    pub fn decode(
        bytes: &[u8],
        identity: &Identity,
        day: &str,
        through_ns: i64,
    ) -> Result<Self, String> {
        if bytes.len() > transport::MAX_SNAPSHOT_BYTES {
            return Err("Research day chart exceeds its bounded size.".into());
        }
        let chart: Self =
            serde_json::from_slice(bytes).map_err(|_| "Invalid Research day chart.")?;
        if chart.version != 1
            || chart.mode != "Research"
            || &chart.identity != identity
            || chart.value_date != day
            || chart.price_points.len() > 2048
            || chart.equity_points.len() > 2048
            || chart.markers.len() > MAX_ITEMS
            || chart.coverage.len() > 512
            || chart
                .markers
                .iter()
                .map(|marker| marker.kind.as_str())
                .collect::<std::collections::BTreeSet<_>>()
                .len()
                > 64
            || chart
                .price_points
                .iter()
                .any(|p| p.time_ns > through_ns || !p.price.is_number())
            || chart.equity_points.iter().any(|p| p.time_ns > through_ns)
            || chart.markers.iter().any(|p| p.time_ns > through_ns)
        {
            return Err("Research day chart identity, cutoff or limits differ.".into());
        }
        Ok(chart)
    }
}
#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct FinalResult {
    pub version: i32,
    pub mode: String,
    pub identity: Identity,
    pub status: String,
    pub start_date: String,
    pub end_date_inclusive: String,
    pub metrics: BTreeMap<String, Metric>,
    pub trades: Vec<Position>,
    pub daily_equity: Vec<Value>,
    pub coverage: Vec<String>,
    pub paid_data: bool,
    pub live_orders: bool,
    pub application_acceptance: bool,
    #[serde(default)]
    pub period_metrics: BTreeMap<String, BTreeMap<String, Metric>>,
    #[serde(default)]
    pub strategy_metrics: BTreeMap<String, BTreeMap<String, Metric>>,
}
impl FinalResult {
    pub fn decode(bytes: &[u8], snapshot: &Snapshot) -> Result<Self, String> {
        if bytes.len() > transport::MAX_SNAPSHOT_BYTES {
            return Err(
                "Final Research result exceeds bounded review size; full journal remains on disk."
                    .into(),
            );
        }
        let result: Self =
            serde_json::from_slice(bytes).map_err(|_| "Invalid final Research result.")?;
        if result.version != 1
            || result.mode != "Research"
            || result.identity != snapshot.identity
            || result.status != snapshot.status
            || result.start_date != snapshot.requested_start
            || result.end_date_inclusive != snapshot.requested_end
            || result.paid_data
            || result.live_orders
            || result.application_acceptance
            || !matches!(result.status.as_str(), "Completed" | "Stopped" | "Failed")
            || result.trades.len() > MAX_POSITIONS
            || result.metrics.len() > 128
            || result.daily_equity.len() > 4096
            || result.trades.iter().any(|position| {
                position.entry_ns > snapshot.through_ns
                    || position.exit_ns.is_some_and(|at| at > snapshot.through_ns)
                    || position
                        .fills
                        .iter()
                        .any(|fill| fill.time_ns > snapshot.through_ns)
            })
        {
            return Err(
                "Final Research result scope, status or bounds differ from this run.".into(),
            );
        }
        Ok(result)
    }
}
#[derive(Default)]
pub struct Workspace {
    pub configuration_path: String,
    pub review_directory: String,
    pub read_only: bool,
    environment_initialized: bool,
    pub start_date: String,
    pub end_date: String,
    pub capital: String,
    pub error: String,
    pub state: String,
    pub current_configuration: Option<Arc<Value>>,
    pub exports: BTreeMap<String, std::path::PathBuf>,
    pub snapshot: Option<Arc<Snapshot>>,
    review_snapshot: Option<Arc<Snapshot>>,
    pub final_result_sha256: Option<String>,
    pub selected_position: Option<String>,
    pub selected_period: String,
    pub selected_fill_page: usize,
    pub selected_chart_day: Option<String>,
    pub day_chart: Option<Arc<DayChart>>,
    pub day_chart_error: Option<String>,
    pub results_tab: bool,
    pub no_charts: bool,
    pub current_charts_enabled: Option<bool>,
    pub stop_requested: bool,
    pub metric_scope: Option<(String, String)>,
    worker: Option<transport::Worker>,
    request: Option<String>,
    terminal: bool,
}
impl Workspace {
    fn bind_request(&mut self, request: String, read_only: bool) {
        self.request = Some(request);
        self.read_only = read_only;
        self.terminal = false;
        self.stop_requested = false;
        self.snapshot = None;
        self.review_snapshot = None;
        self.current_configuration = None;
        self.current_charts_enabled = None;
        self.final_result_sha256 = None;
        self.exports.clear();
        self.day_chart = None;
        self.selected_chart_day = None;
        self.day_chart_error = None;
        self.selected_position = None;
        self.selected_period.clear();
        self.selected_fill_page = 0;
        self.metric_scope = None;
        self.results_tab = false;
        self.error.clear();
        self.state = if read_only { "Observing" } else { "Preparing" }.into();
    }
    pub fn active(&self) -> bool {
        self.request.is_some() && !self.terminal && !self.read_only
    }
    pub fn apply_snapshot(&mut self, snapshot: Snapshot) -> Result<(), String> {
        self.apply_shared_snapshot(Arc::new(snapshot))
    }
    fn apply_shared_snapshot(&mut self, snapshot: Arc<Snapshot>) -> Result<(), String> {
        if let Some(old) = &self.snapshot {
            if snapshot.identity != old.identity {
                return Err(
                    "Research snapshot belongs to another run/configuration/engine.".into(),
                );
            }
            if snapshot.sequence < old.sequence {
                return Ok(());
            }
            if snapshot.sequence == old.sequence && *snapshot != **old {
                return Err("Research sequence was reused with changed contents.".into());
            }
            if matches!(old.status.as_str(), "Completed" | "Stopped" | "Failed")
                && snapshot.status != old.status
            {
                return Err("A terminal Research run cannot resume or change disposition.".into());
            }
        }
        self.state = snapshot.status.clone();
        self.snapshot = Some(snapshot);
        Ok(())
    }
    fn receive(&mut self) {
        let update = self.worker.as_ref().and_then(|worker| worker.take());
        if let Some(update) = update {
            if self.request.as_deref() != Some(update.request_id.as_str()) {
                return;
            }
            if update.exited || !update.exports.is_empty() {
                self.exports = update.exports;
            }
            self.current_charts_enabled = update.charts_enabled;
            if let Some(configuration) = update.configuration {
                self.current_configuration = Some(configuration);
            }
            let mut accepted = true;
            if let Some(snapshot) = update.snapshot {
                match self.apply_shared_snapshot(snapshot) {
                    Ok(()) => self.error.clear(),
                    Err(error) => {
                        accepted = false;
                        self.error = error;
                    }
                }
            }
            if let Some(result) = update
                .final_result
                .filter(|_| accepted && update.final_result_sha256 != self.final_result_sha256)
            {
                if let Some(original) = &self.snapshot {
                    let mut view = (**original).clone();
                    view.positions = result.trades.clone();
                    view.metrics = result.metrics.clone();
                    view.daily_equity = result.daily_equity.clone();
                    if !result.period_metrics.is_empty() {
                        view.period_metrics = result.period_metrics.clone();
                    }
                    if !result.strategy_metrics.is_empty() {
                        view.strategy_metrics = result.strategy_metrics.clone();
                    }
                    self.review_snapshot = Some(Arc::new(view));
                    self.final_result_sha256 = update.final_result_sha256;
                }
            }
            if update.selected_day == self.selected_chart_day {
                if let Some(chart) = update.day_chart {
                    self.day_chart = Some(chart);
                }
                self.day_chart_error = update.day_error;
            }
            if let Some(error) = update.error {
                self.error = error;
            }
            if update.failure_recorded {
                self.state = "Failed".into();
            }
            if update.exited {
                self.terminal = true;
                if self.state == "Completed" && update.exit_code != Some(0) {
                    self.state = "Failed".into();
                    self.error="Runner did not exit successfully; retained observations are diagnostic, not accepted completed output.".into();
                }
                if !matches!(self.state.as_str(), "Completed" | "Stopped" | "Failed") {
                    self.state = "Failed".into();
                    self.error="Research runner exited without a terminal snapshot; output is not accepted as completed.".into();
                }
            }
        }
    }
    pub fn draw(&mut self, ui: &mut egui::Ui) {
        if !self.environment_initialized {
            if self.configuration_path.is_empty() {
                self.configuration_path =
                    std::env::var("IFM_RESEARCH_CONFIGURATION").unwrap_or_default();
            }
            self.environment_initialized = true;
        }
        self.receive();
        ui.ctx()
            .request_repaint_after(std::time::Duration::from_secs(1));
        ui.label("Research simulation • shared C# strategy calculations • local files • separate from Application accepted executions");
        if !self.error.is_empty() {
            ui.colored_label(egui::Color32::LIGHT_RED, &self.error);
        }
        let active = self.active();
        egui::CollapsingHeader::new(if active {
            "Next-run draft (current frozen identity below)"
        } else {
            "Research input"
        })
        .default_open(!active)
        .show(ui, |ui| {
            ui.add_enabled_ui(!active, |ui| {
                research_input_grid(ui, &mut self.configuration_path, &mut self.start_date, &mut self.end_date, &mut self.capital);
                if ui
                    .add_enabled(!active, egui::Button::new("Load manifest selections"))
                    .clicked()
                {
                    match transport::load_configuration(&self.configuration_path) {
                        Ok(value) => {
                            self.start_date =
                                value["startDate"].as_str().unwrap_or_default().into();
                            self.end_date = value["endDateInclusive"]
                                .as_str()
                                .unwrap_or_default()
                                .into();
                            self.capital = value["initialCapitalUsd"].to_string();
                            self.error.clear();
                        }
                        Err(error) => self.error = error,
                    }
                }
                ui.checkbox(
                    &mut self.no_charts,
                    "Headless calculation (retain final results)",
                );
            });
        });
        ui.add_enabled_ui(!active, |ui| {
            ui.horizontal(|ui| {
                ui.label("Research output directory");
                research_text_input(ui, &mut self.review_directory, 520.0);
                if ui.button("Open Research output (read-only)").clicked() {
                    match transport::Worker::observe(&self.review_directory, ui.ctx().clone()) {
                        Ok((worker, request)) => {
                            self.worker = Some(worker);
                            self.bind_request(request, true);
                        }
                        Err(error) => self.error = error,
                    }
                }
            });
        });
        if self.read_only {
            ui.small("Read-only external Research observation. This view cannot stop, adopt or terminate its runner; closing leaves it untouched.");
        }
        ui.horizontal(|ui| {
            if ui
                .add_enabled(!active, egui::Button::new("Start Research"))
                .clicked()
            {
                let request = uuid::Uuid::new_v4().to_string();
                match transport::Worker::start(
                    transport::Start {
                        request_id: request.clone(),
                        configuration: self.configuration_path.clone(),
                        first: self.start_date.clone(),
                        last: self.end_date.clone(),
                        capital: self.capital.clone(),
                        no_charts: self.no_charts,
                    },
                    ui.ctx().clone(),
                ) {
                    Ok(worker) => {
                        self.worker = Some(worker);
                        self.bind_request(request, false);
                    }
                    Err(error) => self.error = error,
                }
            }
            if ui
                .add_enabled(
                    active && !self.stop_requested,
                    egui::Button::new("Stop Research"),
                )
                .clicked()
            {
                if let Some(worker) = &self.worker {
                    match worker.stop() {
                        Ok(()) => self.stop_requested = true,
                        Err(error) => self.error = error,
                    }
                }
            }
            ui.label(format!(
                "Research state: {}",
                if self.state.is_empty() {
                    "Not started"
                } else {
                    &self.state
                }
            ));
        });
        if self.stop_requested && active {
            ui.label("Stop requested; waiting for the actual terminal result and runner exit.");
        }
        let Some(snapshot) = self
            .review_snapshot
            .clone()
            .or_else(|| self.snapshot.clone())
        else {
            ui.label("No Research snapshot published. Application charts/results are never substituted here.");
            return;
        };
        ui.label(format!("Run {} • generation {} • CME {} through {}", snapshot.run_id, snapshot.generation, snapshot.requested_start, snapshot.requested_end));
        ui.small(format!("Observation through {} • publication {}", ns_label(snapshot.through_ns), snapshot.sequence));
        ui.small("Warmup/calibration do not contribute scored P&L; charts fill when scored observations begin.");
        if let Some(error) = &snapshot.failure { ui.colored_label(egui::Color32::LIGHT_RED, error); }
        egui::CollapsingHeader::new("Run provenance, coverage and exports").default_open(false).show(ui, |ui| {
        for (name, path) in &self.exports {
            ui.horizontal(|ui| {
                ui.label(format!("Retained export {name}: {}", path.display()));
                if ui.button(format!("Copy {name} path")).clicked() {
                    ui.ctx().copy_text(path.display().to_string());
                }
            });
        }
        if let Some(output) = self
            .worker
            .as_ref()
            .and_then(|worker| worker.output_directory())
        {
            ui.horizontal(|ui| {
                ui.label(format!("{}: {}", if self.read_only { "Observed Research output (read-only)" } else { "Owned Research output" }, output.display()));
                if ui.button("Copy output directory").clicked() {
                    ui.ctx().copy_text(output.display().to_string());
                }
            });
            if self.final_result_sha256.is_some() {
                ui.small(format!(
                    "JSON export: {}",
                    output.join("result.json").display()
                ));
            }
        }
        if let Some(hash) = &self.final_result_sha256 {
            ui.small(format!("Retained final Research report SHA-256: {hash}"));
        } else {
            ui.small("Bounded live snapshot; position/marker history may be a retained suffix until the full final report is available.");
        }
        ui.label(format!(
            "Research {} • generation {} • {} through {} • engine {}",
            snapshot.run_id,
            snapshot.generation,
            snapshot.requested_start,
            snapshot.requested_end,
            snapshot.identity.engine_sha256
        ));
        ui.small(format!(
            "Through {} • source {} • configuration {}",
            ns_label(snapshot.through_ns),
            snapshot.identity.source_sha256,
            snapshot.identity.configuration_sha256
        ));
        if let Some(configuration) = &self.current_configuration {
            ui.label(format!(
                "Frozen source resolution: {} • capital USD {} • strategy {} • detector {}",
                configuration["sourceLineage"]
                    .as_str()
                    .unwrap_or("Unavailable"),
                configuration["initialCapitalUsd"],
                configuration["strategyBundle"]
                    .as_str()
                    .unwrap_or("Runner default; see exact config"),
                configuration["detectorPolicy"]
                    .as_str()
                    .unwrap_or("Runner default; see exact config")
            ));
            egui::CollapsingHeader::new("Current Research frozen configuration").show(ui, |ui| {
                ui.monospace(
                    serde_json::to_string_pretty(configuration.as_ref()).unwrap_or_default(),
                );
            });
        }
        for qualification in &snapshot.coverage {
            ui.label(qualification);
        }
        });
        ui.horizontal(|ui| {
            ui.selectable_value(&mut self.results_tab, false, "Charts and metrics");
            ui.selectable_value(&mut self.results_tab, true, "Year / month / day results");
        });
        egui::ScrollArea::both()
            .id_salt("research-output")
            .show(ui, |ui| {
                if !self.results_tab {
                    ui.horizontal(|ui|{ui.label(self.selected_chart_day.as_ref().map(|day|format!("Day chart: {day}")).unwrap_or_else(||"Whole scored range chart".into()));if self.selected_chart_day.is_some()&&ui.button("Whole range").clicked(){self.selected_chart_day=None;self.day_chart=None;self.day_chart_error=None;self.metric_scope=None;if let Some(worker)=&self.worker{worker.select_day(None);}}});
                if let Some(error)=&self.day_chart_error{ui.label(error);}
                if let Some(day)=&self.day_chart{for qualification in &day.coverage{ui.small(qualification);}}
                if snapshot.price_points.is_empty()&&snapshot.equity_points.is_empty()&&self.day_chart.is_none(){ui.label("NoLiveRangeSeries — range chart series were not published. Completed day pages and metrics may still be available.");}
                let (price_points,equity_points,markers)=if let Some(day)=&self.day_chart{(day.price_points.as_slice(),day.equity_points.as_slice(),day.markers.as_slice())}else{(snapshot.price_points.as_slice(),snapshot.equity_points.as_slice(),snapshot.markers.as_slice())};
                if self.current_charts_enabled==Some(false){ui.label("Charts were disabled for this Research run; authoritative metrics and trade results remain available.");}
                let view_day=self.day_chart.as_ref().map(|chart|chart.value_date.as_str()).unwrap_or("range");
                if let Some(id) = draw_charts(ui,price_points,equity_points,markers,(&snapshot.run_id,snapshot.generation,view_day)) {
                        self.selected_position = Some(id);
                        self.results_tab = true;
                    }
                    ui.strong("Authoritative Research metrics — published basis and coverage");
                    egui::ComboBox::from_id_salt("research-metric-scope")
                        .selected_text(
                            self.metric_scope
                                .as_ref()
                                .map(|(kind, key)| format!("{kind}: {key}"))
                                .unwrap_or_else(|| "Whole Research run".into()),
                        )
                        .show_ui(ui, |ui| {
                            ui.selectable_value(&mut self.metric_scope, None, "Whole Research run");
                            for (kind, scopes) in [
                                ("Period", &snapshot.period_metrics),
                                ("Strategy", &snapshot.strategy_metrics),
                            ] {
                                for key in scopes.keys() {
                                    ui.selectable_value(
                                        &mut self.metric_scope,
                                        Some((kind.into(), key.clone())),
                                        format!("{kind}: {key}"),
                                    );
                                }
                            }
                        });
                    let metrics = match self.metric_scope.as_ref() {
                        Some((kind, key)) if kind == "Period" => snapshot.period_metrics.get(key).or_else(||self.day_chart.as_ref().filter(|chart|&chart.value_date==key&&!chart.metrics.is_empty()).map(|chart|&chart.metrics)),
                        Some((_, key)) => snapshot.strategy_metrics.get(key),
                        None => Some(&snapshot.metrics),
                    };
                    if let Some(metrics) = metrics {
                        draw_metrics(ui, metrics, "research-metrics");
                    } else {
                        ui.label("Selected metric scope is unavailable in this snapshot.");
                    }
                    egui::CollapsingHeader::new("Frozen simulation / execution model").show(
                        ui,
                        |ui| {
                            ui.monospace(
                                serde_json::to_string_pretty(&snapshot.execution)
                                    .unwrap_or_default(),
                            );
                        },
                    );
                } else {
                    self.draw_tree(ui, &snapshot);
                }
            });
    }
    fn draw_tree(&mut self, ui: &mut egui::Ui, snapshot: &Snapshot) {
        ui.small("Simulated positions grouped by original opening-fill CME value date. Global metrics above are not recomputed for tree selections.");
        let mut groups: BTreeMap<String, BTreeMap<String, BTreeMap<String, Vec<&Position>>>> =
            BTreeMap::new();
        for daily in &snapshot.daily_equity {
            if let Some(day) = daily["valueDate"].as_str().filter(|day| {
                day.len() == 10 && chrono::NaiveDate::parse_from_str(day, "%Y-%m-%d").is_ok()
            }) {
                groups
                    .entry(day[..4].into())
                    .or_default()
                    .entry(day[..7].into())
                    .or_default()
                    .entry(day.into())
                    .or_default();
            }
        }
        let mut undated = Vec::new();
        for position in &snapshot.positions {
            let day = position_value_date(position);
            if let Some(day) = day {
                groups
                    .entry(day[..4].into())
                    .or_default()
                    .entry(day[..7].into())
                    .or_default()
                    .entry(day.into())
                    .or_default()
                    .push(position);
            } else {
                undated.push(position);
            }
        }
        for (year, months) in groups {
            egui::CollapsingHeader::new(year).show(ui, |ui| {
                for (month, days) in months {
                    egui::CollapsingHeader::new(month).show(ui, |ui| {
                        for (day, positions) in days {
                            egui::CollapsingHeader::new(&day).show(ui, |ui| {
                                if ui.button("Zoom this CME day").clicked(){
                                    self.selected_chart_day=Some(day.clone());self.metric_scope=Some(("Period".into(),day.clone()));self.selected_period=day.clone();self.day_chart=None;self.day_chart_error=None;self.results_tab=false;
                                    if let Some(worker)=&self.worker{worker.select_day(Some(day.clone()));}else{self.day_chart_error=Some("Owned Research observer unavailable; day page was not loaded.".into());}
                                }
                                for position in positions {
                                    if ui
                                        .selectable_label(
                                            self.selected_position.as_ref()
                                                == Some(&position.position_id),
                                            format!(
                                                "{} • {} • {}",
                                                position.position_id,
                                                position.policy,
                                                position.status
                                            ),
                                        )
                                        .clicked()
                                    {
                                        self.selected_position = Some(position.position_id.clone());
                                        self.selected_fill_page = 0;
                                        self.selected_period = day.clone();
                                    }
                                }
                            });
                        }
                    });
                }
            });
        }
        if !undated.is_empty() {
            egui::CollapsingHeader::new("Opening CME value date unavailable").show(ui, |ui| {
                for position in undated {
                    if ui
                        .selectable_label(
                            self.selected_position.as_ref() == Some(&position.position_id),
                            &position.position_id,
                        )
                        .clicked()
                    {
                        self.selected_position = Some(position.position_id.clone());
                        self.selected_period.clear();
                    }
                }
            });
        }
        if !self.selected_period.is_empty() {
            if let Some(metrics) =
                snapshot
                    .period_metrics
                    .get(&self.selected_period)
                    .or_else(|| {
                        self.day_chart
                            .as_ref()
                            .filter(|chart| {
                                chart.value_date == self.selected_period
                                    && !chart.metrics.is_empty()
                            })
                            .map(|chart| &chart.metrics)
                    })
            {
                draw_metrics(ui, metrics, "research-selected-period-metrics");
            } else {
                ui.label(
                    "Selected period metrics unavailable; whole-run totals are not substituted.",
                );
            }
        }
        if let Some(id) = &self.selected_position {
            if let Some(position) = snapshot.positions.iter().find(|p| &p.position_id == id) {
                ui.separator();
                ui.strong("Selected simulated position");
                draw_position_detail(ui, position, &mut self.selected_fill_page);
            }
        }
        if snapshot.positions.is_empty() {
            ui.label("No simulated positions in this published snapshot.");
        }
    }
}
pub fn ns_label(ns: i64) -> String {
    chrono::DateTime::from_timestamp(
        ns.div_euclid(1_000_000_000),
        ns.rem_euclid(1_000_000_000) as u32,
    )
    .map(|time| {
        time.with_timezone(&chrono_tz::America::New_York)
            .format("%Y-%m-%d %H:%M:%S%.3f %Z")
            .to_string()
    })
    .unwrap_or_else(|| "Unavailable timestamp".into())
}
fn draw_charts(
    ui: &mut egui::Ui,
    price_points: &[PricePoint],
    equity_points: &[EquityPoint],
    markers: &[Marker],
    scope: (&str, i64, &str),
) -> Option<String> {
    let mut selected = None;
    let price: Vec<[f64; 2]> = price_points
        .iter()
        .filter_map(|p| Some([p.time_ns as f64 / 1e9, p.price.as_f64()?]))
        .collect();
    let response = egui_plot::Plot::new(("research-price", scope))
        .height(240.0)
        .legend(egui_plot::Legend::default())
        .x_axis_formatter(|mark, _| super::charts::market_axis_label(mark.value))
        .show(ui, |plot| {
            plot.line(egui_plot::Line::new(
                "ES price",
                egui_plot::PlotPoints::from(price),
            ));
            let mut groups: BTreeMap<&str, Vec<[f64; 2]>> = BTreeMap::new();
            for marker in markers {
                if let Some(price) = marker.price.as_f64() {
                    groups
                        .entry(&marker.kind)
                        .or_default()
                        .push([marker.time_ns as f64 / 1e9, price]);
                }
            }
            for (kind, points) in groups {
                plot.points(egui_plot::Points::new(kind, points).radius(4.0_f32));
            }
        });
    if response.response.clicked() {
        if let Some(pointer) = response.response.interact_pointer_pos() {
            let nearest = markers
                .iter()
                .filter(|marker| !marker.position_id.is_empty())
                .filter_map(|marker| {
                    let point = egui_plot::PlotPoint::new(
                        marker.time_ns as f64 / 1e9,
                        marker.price.as_f64()?,
                    );
                    Some((
                        marker,
                        response
                            .transform
                            .position_from_point(&point)
                            .distance_sq(pointer),
                    ))
                })
                .min_by(|left, right| left.1.total_cmp(&right.1));
            if let Some((marker, distance)) = nearest.filter(|(_, distance)| *distance <= 100.0) {
                let _ = distance;
                selected = Some(marker.position_id.clone());
            }
        }
    }
    ui.small("Source-published detector / simulated fill markers • Eastern time • click a position marker for exact detail. Display sampling is not tick-exact drawdown.");
    if !markers.iter().any(|marker| {
        matches!(marker.kind.as_str(), "DC" | "Extension")
            || marker.kind.contains(".DC.")
            || marker.kind.contains(".Extension.")
    }) {
        ui.small("DC / extension overlay has not been published in this snapshot.");
    }
    let has_pnl = equity_points
        .iter()
        .any(|point| point.closed_pnl_usd.is_some() || point.marked_pnl_usd.is_some());
    ui.strong(if has_pnl {
        "Owner-published realized / marked P&L (USD)"
    } else {
        "Legacy equity (USD) — P&L series not published"
    });
    egui_plot::Plot::new(("research-equity", scope))
        .height(220.0)
        .legend(egui_plot::Legend::default())
        .x_axis_formatter(|mark, _| super::charts::market_axis_label(mark.value))
        .show(ui, |plot| {
            for (name, points) in equity_display_series(equity_points) {
                plot.line(egui_plot::Line::new(
                    name,
                    egui_plot::PlotPoints::from(points),
                ));
            }
        });
    ui.strong("Owner-published drawdown (USD) • separate axis");
    egui_plot::Plot::new(("research-drawdown", scope))
        .height(120.0)
        .x_axis_formatter(|mark, _| super::charts::market_axis_label(mark.value))
        .show(ui, |plot| {
            let points: Vec<[f64; 2]> = equity_points
                .iter()
                .filter_map(|point| {
                    Some([point.time_ns as f64 / 1e9, point.drawdown_usd.as_f64()?])
                })
                .collect();
            plot.line(egui_plot::Line::new(
                "Drawdown USD",
                egui_plot::PlotPoints::from(points),
            ));
        });
    selected
}

/// Fixed Research input rows avoid egui Grid's cached-cell clipping after manifest loading.
fn research_input_grid(ui: &mut egui::Ui, manifest: &mut String, first: &mut String, last: &mut String, capital: &mut String) -> [egui::Response; 4] {
    fn row(ui: &mut egui::Ui, label: &str, field: impl FnOnce(&mut egui::Ui) -> egui::Response) -> egui::Response {
        ui.horizontal(|ui| {
            ui.add_sized(egui::vec2(200.0, 20.0), egui::Label::new(label));
            field(ui)
        }).inner
    }
    let manifest = row(ui, "Local configuration manifest", |ui| ui.add_sized(egui::vec2(520.0, 20.0), egui::TextEdit::singleline(manifest).desired_width(520.0)));
    let first = row(ui, "First CME date (YYYY-MM-DD)", |ui| super::date_input_width(ui, first, "research-first-date", None, 120.0));
    let last = row(ui, "Last CME date, inclusive", |ui| super::date_input_width(ui, last, "research-last-date", None, 120.0));
    let capital = row(ui, "Initial capital (USD)", |ui| ui.add_sized(egui::vec2(140.0, 20.0), egui::TextEdit::singleline(capital).desired_width(140.0)));
    [manifest, first, last, capital]
}
fn research_text_input(ui: &mut egui::Ui, value: &mut String, width: f32) -> egui::Response {
    ui.add(egui::TextEdit::singleline(value).desired_width(width))
}
pub fn metric_label(key: &str) -> String {
    match key {
        "grossUsd" => "Gross P&L", "feesUsd" => "Commissions", "modeledSlippageUsd" => "Modeled slippage",
        "netUsd" => "Net P&L", "unrealizedUsd" => "Unrealized P&L", "closedTrades" => "Closed trades",
        "wins" => "Wins", "losses" => "Losses", "breakevens" => "Breakevens", "winRate" => "Win rate",
        "lossRate" => "Loss rate", "averageWinnerUsd" => "Average winner", "averageLoserUsd" => "Average loser",
        "expectancyUsd" => "Expectancy / trade", "profitFactor" => "Profit factor", "closedEquityUsd" => "Closed equity",
        "closedDrawdownUsd" => "Max closed drawdown", "markedEquityUsd" => "Marked equity", "markedDrawdownUsd" => "Max marked drawdown",
        "openQuantity" => "Open contracts", "averageHoldingSeconds" => "Average holding time", "exposureFraction" => "Exposure",
        "quantitySeconds" => "Contract-seconds", "capitalReturn" => "Capital return", "marginReturn" => "Margin return",
        "dailySharpe" => "Daily Sharpe", "dailySortino" => "Daily Sortino", "annualizedReturn" => "Annualized return",
        _ => return key.chars().enumerate().flat_map(|(i,c)| if c.is_uppercase() && i > 0 {vec![' ',c]} else {vec![c]}).collect(),
    }.into()
}
/// Formatting only: no aggregation, scoring or financial recomputation. Exact values remain in hover/details.
pub fn compact_metric(key: &str, metric: &Metric) -> String {
    let Some(raw) = &metric.value else { return metric.display(); };
    let Some(number) = raw.parse::<f64>().ok().filter(|v| v.is_finite()) else { return metric.display(); };
    if matches!(key, "winRate" | "lossRate" | "capitalReturn" | "annualizedReturn" | "exposureFraction" | "marginReturn") {
        return format!("{:.2}%", number * 100.0);
    }
    match metric.unit.as_str() {
        "USD" => format!("{number:.2} USD"),
        "count" | "contracts" if raw.parse::<i64>().is_ok() => raw.clone(),
        "ratio" => format!("{number:.2}"),
        "seconds" | "contract-seconds" => format!("{number:.2} {}", metric.unit),
        _ => metric.display(),
    }
}
pub fn metric_pairs(width: f32) -> usize { ((width / 300.0).floor() as usize).clamp(1,3) }
fn draw_metrics(ui: &mut egui::Ui, metrics: &BTreeMap<String, Metric>, salt: &str) {
    let pairs = metric_pairs(ui.available_width());
    egui::Grid::new(salt).num_columns(pairs * 2).striped(true).show(ui, |ui| {
        for (index, (key, metric)) in metrics.iter().enumerate() {
            ui.label(metric_label(key));
            ui.strong(compact_metric(key, metric)).on_hover_text(format!("{key}: {}\nBasis: {}", metric.display(), metric.basis));
            if (index + 1) % pairs == 0 { ui.end_row(); }
        }
        if metrics.len() % pairs != 0 { ui.end_row(); }
    });
}

pub fn position_value_date(position: &Position) -> Option<&str> {
    position
        .fills
        .iter()
        .filter(|fill| {
            fill.position_id == position.position_id
                && (fill.kind.eq_ignore_ascii_case("Open")
                    || fill.kind.eq_ignore_ascii_case("Opening"))
        })
        .min_by_key(|fill| fill.time_ns)
        .map(|fill| fill.value_date.as_str())
        .filter(|day| day.len() == 10 && chrono::NaiveDate::parse_from_str(day, "%Y-%m-%d").is_ok())
}

fn draw_position_detail(ui: &mut egui::Ui, position: &Position, page: &mut usize) {
    egui::Grid::new("research-position-detail")
        .striped(true)
        .show(ui, |ui| {
            for (label, value) in [
                ("Simulated position", position.position_id.clone()),
                ("Strategy", position.policy.clone()),
                ("Contract", position.contract.clone()),
                (
                    "Side",
                    if position.direction > 0 {
                        "Long".into()
                    } else {
                        "Short".into()
                    },
                ),
                ("Executed quantity", position.quantity.to_string()),
                ("Open quantity", position.open_quantity.to_string()),
                ("Status", position.status.clone()),
                ("Entry (Eastern)", ns_label(position.entry_ns)),
                ("Entry price", position.entry_price.to_string()),
                (
                    "Exit (Eastern)",
                    position
                        .exit_ns
                        .map(ns_label)
                        .unwrap_or_else(|| "Not closed".into()),
                ),
                (
                    "Exit price",
                    position
                        .exit_price
                        .as_ref()
                        .map(Value::to_string)
                        .unwrap_or_else(|| "Unavailable".into()),
                ),
                ("Gross USD", position.gross_usd.to_string()),
                ("Fees USD", position.fees_usd.to_string()),
                (
                    "Modeled slippage USD",
                    position.modeled_slippage_usd.to_string(),
                ),
                ("Net USD", position.net_usd.to_string()),
                (
                    "Outcome",
                    position
                        .outcome
                        .clone()
                        .unwrap_or_else(|| "Not final".into()),
                ),
            ] {
                ui.label(label);
                ui.label(value).on_hover_text(format!(
                    "Exact source entryNs={} / exitNs={:?}",
                    position.entry_ns, position.exit_ns
                ));
                ui.end_row();
            }
        });
    if let Some(context) = &position.context {
        egui::CollapsingHeader::new("Frozen DC / entry context and source identities").show(
            ui,
            |ui| {
                ui.monospace(serde_json::to_string_pretty(context).unwrap_or_default());
            },
        );
    }
    let pages = position.fills.len().div_ceil(128).max(1);
    *page = (*page).min(pages - 1);
    ui.horizontal(|ui| {
        if ui
            .add_enabled(*page > 0, egui::Button::new("Previous simulated fill page"))
            .clicked()
        {
            *page -= 1;
        }
        ui.label(format!("Fill page {} / {pages}", *page + 1));
        if ui
            .add_enabled(
                *page + 1 < pages,
                egui::Button::new("Next simulated fill page"),
            )
            .clicked()
        {
            *page += 1;
        }
    });
    egui::ScrollArea::horizontal()
        .id_salt("research-simulated-fills")
        .show(ui, |ui| {
            egui::Grid::new("research-fill-grid")
                .striped(true)
                .show(ui, |ui| {
                    for label in [
                        "Simulated fill",
                        "Role",
                        "CME value date",
                        "Time (Eastern)",
                        "Quantity",
                        "Price",
                        "Commission USD",
                        "Slippage USD",
                    ] {
                        ui.strong(label);
                    }
                    ui.end_row();
                    for fill in position.fills.iter().skip(*page * 128).take(128) {
                        for value in [
                            fill.fill_id.clone(),
                            fill.kind.clone(),
                            fill.value_date.clone(),
                            ns_label(fill.time_ns),
                            fill.quantity.to_string(),
                            fill.price.to_string(),
                            fill.commission_usd.to_string(),
                            fill.modeled_slippage_usd.to_string(),
                        ] {
                            ui.label(value)
                                .on_hover_text(format!("Exact source timeNs={}", fill.time_ns));
                        }
                        ui.end_row();
                    }
                });
        });
}

#[cfg(test)]
mod lifecycle_tests {
    use super::*;
    #[test]
    fn observe_then_owned_start_restores_exclusive_control_and_stop() {
        let mut state = Workspace::default();
        state.bind_request("review".into(), true);
        assert!(!state.active());
        state.bind_request("owned".into(), false);
        assert!(state.active());
        assert!(!state.read_only);
        assert!(!state.stop_requested);
        assert_eq!(state.state, "Preparing");
    }
    #[test]
    fn stopped_run_then_fresh_start_clears_stop_and_retained_view_but_preserves_draft() {
        let mut state = Workspace::default();
        state.capital = "50000".into();
        state.start_date = "2026-11-04".into();
        state.bind_request("first".into(), false);
        state.stop_requested = true;
        state.terminal = true;
        state
            .exports
            .insert("result.json".into(), "old/result.json".into());
        state.current_charts_enabled = Some(false);
        state.selected_chart_day = Some("2026-11-04".into());
        state.day_chart_error = Some("old error".into());
        state.selected_position = Some("old trade".into());
        state.final_result_sha256 = Some("old hash".into());
        state.selected_fill_page = 7;
        state.metric_scope = Some(("Period".into(), "old".into()));
        state.bind_request("second".into(), false);
        assert!(state.active());
        assert!(!state.stop_requested);
        assert!(state.exports.is_empty());
        assert!(state.current_charts_enabled.is_none());
        assert!(state.selected_chart_day.is_none());
        assert!(state.day_chart_error.is_none());
        assert!(state.selected_position.is_none());
        assert!(state.final_result_sha256.is_none());
        assert_eq!(state.selected_fill_page, 0);
        assert!(state.metric_scope.is_none());
        assert_eq!(state.capital, "50000");
        assert_eq!(state.start_date, "2026-11-04");
    }
}

/// Selects published display fields only. Currency subtraction belongs to the backend.
pub fn equity_display_series(points: &[EquityPoint]) -> Vec<(String, Vec<[f64; 2]>)> {
    let pnl = points
        .iter()
        .any(|point| point.closed_pnl_usd.is_some() || point.marked_pnl_usd.is_some());
    [("Closed", false), ("Marked", true)]
        .into_iter()
        .map(|(name, marked)| {
            let values = points
                .iter()
                .filter_map(|point| {
                    let value = if pnl {
                        if marked {
                            point.marked_pnl_usd.as_ref()
                        } else {
                            point.closed_pnl_usd.as_ref()
                        }
                    } else {
                        Some(if marked {
                            &point.marked_equity_usd
                        } else {
                            &point.closed_equity_usd
                        })
                    };
                    Some([point.time_ns as f64 / 1e9, value?.as_f64()?])
                })
                .collect();
            (
                format!("{name} {} (USD)", if pnl { "P&L" } else { "equity" }),
                values,
            )
        })
        .collect()
}

#[cfg(test)]
mod presentation_tests {
    use super::*;
    #[test]
    fn actual_research_rows_keep_visible_manifest_width_through_header_load_and_disable_frames() {
        let ctx = egui::Context::default();
        let mut manifest = String::new();
        let mut first = String::new();
        let mut last = String::new();
        let mut capital = String::new();
        for frame in 0..5 {
            if frame == 1 {
                manifest = "E:/IFM/Backtesting/research/configuration-with-complete-calendar-and-explicit-frozen-session-manifest.json".into();
                first = "2026-11-04".into(); last = first.clone(); capital = "50000".into();
            }
            if frame == 2 { capital = "1000000.25".into(); }
            let input = egui::RawInput { screen_rect: Some(egui::Rect::from_min_size(egui::Pos2::ZERO, egui::vec2(1280.0, 800.0))), ..Default::default() };
            let mut widths = Vec::new();
            let output = ctx.run(input, |ctx| {
                egui::CentralPanel::default().show(ctx, |ui| {
                    ui.style_mut().spacing.text_edit_width = 40.0;
                    ui.label("Research simulation • local files");
                    egui::CollapsingHeader::new("Research input").default_open(true).show(ui, |ui| {
                        ui.add_enabled_ui(frame != 3, |ui| {
                            widths = research_input_grid(ui, &mut manifest, &mut first, &mut last, &mut capital).map(|response| response.interact_rect.width()).to_vec();
                        });
                    });
                });
            });
            assert!(widths[0] >= 519.9, "frame{frame}: visibly interactive manifest {}px", widths[0]);
            assert!(widths[1] >= 119.9, "frame{frame}: first date {}px", widths[1]);
            assert!(widths[2] >= 119.9, "frame{frame}: last date {}px", widths[2]);
            assert!(widths[3] >= 139.9, "frame{frame}: capital {}px", widths[3]);
            if frame > 0 {
                let paint_widths: Vec<f32> = output.shapes.iter().filter_map(|shape| match &shape.shape {
                    egui::Shape::Text(text) if text.galley.text() == manifest => Some(shape.clip_rect.width()),
                    _ => None,
                }).collect();
                assert!(paint_widths.iter().any(|width| *width >= 510.0), "frame{frame}: actual manifest text paint clip {paint_widths:?}");
            }
        }
    }
    fn metric(value: Option<&str>, unit: &str) -> Metric { Metric { value: value.map(str::to_owned), unit: unit.into(), basis: "Owner authenticated published value".into(), unavailable_reason: Some("Incomplete eligible-day evidence".into()) } }
    #[test]
    fn compact_metric_formats_display_only_and_preserves_exact_owner_strings() {
        for (key, raw, unit, expected) in [
            ("grossUsd", "34550.00", "USD", "34550.00 USD"),
            ("averageLoserUsd", "-403.23640287769784172661870504", "USD", "-403.24 USD"),
            ("winRate", "0.6128133704735376044568245125", "ratio", "61.28%"),
            ("capitalReturn", "0.479224", "ratio", "47.92%"),
            ("annualizedReturn", "0.22714933105852175", "ratio", "22.71%"),
            ("exposureFraction", "0.0039379955157167139404873797", "ratio", "0.39%"),
            ("dailySharpe", "2.1863245762874342", "ratio", "2.19"),
            ("profitFactor", "1.4274979455791682619724652301", "ratio", "1.43"),
            ("closedTrades", "359", "count", "359"),
        ] {
            let owner = metric(Some(raw), unit);
            assert_eq!(compact_metric(key, &owner), expected);
            assert_eq!(owner.value.as_deref(), Some(raw));
            assert!(owner.display().contains(raw));
        }
    }
    #[test]
    fn metric_unavailable_or_non_numeric_owner_value_is_never_invented_or_zeroed() {
        let missing = metric(None, "ratio");
        assert!(compact_metric("dailySharpe", &missing).contains("Incomplete eligible-day evidence"));
        let opaque = metric(Some("Owner-defined diagnostic"), "USD");
        assert_eq!(compact_metric("netUsd", &opaque), opaque.display());
        assert_eq!(metric_label("closedDrawdownUsd"), "Max closed drawdown");
        assert_eq!(metric_label("dailySharpe"), "Daily Sharpe");
    }
    #[test]
    fn metric_grid_is_responsive_and_has_at_most_three_label_value_pairs() {
        assert_eq!(metric_pairs(200.0), 1); assert_eq!(metric_pairs(650.0), 2);
        assert_eq!(metric_pairs(1100.0), 3); assert_eq!(metric_pairs(5000.0), 3);
    }
    #[test]
    fn only_dedicated_backtesting_shell_hides_development_panels() {
        use super::super::workspace_mode::dedicated_shell;
        assert!(dedicated_shell(true, true));
        assert!(!dedicated_shell(false, true)); assert!(!dedicated_shell(true, false)); assert!(!dedicated_shell(false, false));
    }
}
