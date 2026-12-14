//! Read-only financial Results. All values and metric bases are calculated by the owning backend.
//! This module cannot submit orders, calculate P&L or acknowledge replay frames.
use super::ControlClient;
use eframe::egui;
use serde::{Deserialize, Serialize};
use std::{
    collections::BTreeMap,
    sync::{Arc, mpsc},
    time::{Duration, Instant},
};
const PAGE_LIMIT: usize = 128;
const MAX_PAGES: usize = 32;
const MAX_TEXT: usize = 2048;
const MAX_PAGE_BYTES: usize = 512 * 1024;
const POLL: Duration = Duration::from_secs(1);

#[derive(Clone, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct Scope {
    pub run_id: String,
    pub generation: i64,
    pub request_sha256: String,
    pub target_registry_sha256: String,
    pub source_manifest_sha256: String,
    pub strategy_preset_sha256: String,
    pub portfolio_id: serde_json::Value,
    pub fund_id: serde_json::Value,
    pub revision: String,
    pub through_logical_utc: String,
    pub observed_at_utc: String,
    pub financial_revision: i64,
    pub consistency_basis: String,
    pub source_read_started_utc: String,
    pub source_read_ended_utc: String,
    pub is_terminal: bool,
    pub coverage: BTreeMap<String, String>,
}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Metric {
    pub value: Option<String>,
    pub unit: String,
    pub basis: String,
    pub unavailable_reason: Option<String>,
}
impl Metric {
    pub fn display(&self) -> String {
        match &self.value {
            Some(value) => format!("{value} {}", self.unit),
            None => format!(
                "Unavailable — {}",
                self.unavailable_reason
                    .as_deref()
                    .unwrap_or("Reason not published")
            ),
        }
    }
}
pub type Metrics = BTreeMap<String, Metric>;
const METRICS: [(&str, &str); 14] = [
    ("grossPnlUsd", "Period ledger gross P&L"),
    ("feesUsd", "Period ledger commissions / fees"),
    ("netPnlUsd", "Period ledger net P&L"),
    ("closedRoundTripGrossUsd", "Closed round-trip gross P&L"),
    ("closedRoundTripFeesUsd", "Closed round-trip fees"),
    ("closedRoundTripNetUsd", "Closed round-trip net P&L"),
    ("closedTrades", "Closed trades"),
    ("wins", "Wins"),
    ("losses", "Losses"),
    ("breakevens", "Breakevens"),
    ("winRate", "Win rate"),
    ("lossRate", "Loss rate"),
    (
        "maximumClosedEquityDrawdownUsd",
        "Maximum closed-equity drawdown",
    ),
    ("dailyMtmSharpe", "Daily mark-to-market Sharpe"),
];

#[derive(Clone, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub enum Selection {
    Index(String, Option<String>),
    Positions(String, PositionState, Option<String>),
    Detail(String, String),
}
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub enum PositionState {
    All,
    Open,
    Closed,
}
impl PositionState {
    fn wire(self) -> &'static str {
        match self {
            Self::All => "all",
            Self::Open => "open",
            Self::Closed => "closed",
        }
    }
}
impl Selection {
    fn route(&self, run_id: &str) -> Result<String, String> {
        let run = uuid::Uuid::parse_str(run_id).map_err(|_| "Invalid Results run identity.")?;
        let base = format!("/api/backtesting/runs/{run}/results");
        Ok(match self {
            Self::Index(parent, after) => format!(
                "{base}?parent={}&limit={PAGE_LIMIT}{}",
                encode(parent)?,
                cursor(after)?
            ),
            Self::Positions(period, state, after) => format!(
                "{base}/positions?period={}&state={}&limit={PAGE_LIMIT}{}",
                encode(period)?,
                state.wire(),
                cursor(after)?
            ),
            Self::Detail(position, period) => format!(
                "{base}/positions/{}?period={}",
                encode(position)?,
                encode(period)?
            ),
        })
    }
}
fn encode(value: &str) -> Result<String, String> {
    if value.is_empty() || value.len() > MAX_TEXT || value.chars().any(char::is_control) {
        return Err("Invalid bounded Results selector.".into());
    }
    Ok(value
        .bytes()
        .map(|b| {
            if b.is_ascii_alphanumeric() || matches!(b, b'-' | b'_' | b'.' | b'~') {
                (b as char).to_string()
            } else {
                format!("%{b:02X}")
            }
        })
        .collect())
}
fn cursor(value: &Option<String>) -> Result<String, String> {
    value
        .as_ref()
        .map(|value| encode(value).map(|value| format!("&after={value}")))
        .unwrap_or(Ok(String::new()))
}

// DTO rows are appended only after the corresponding immutable scope is checked.
#[derive(Clone, Debug)]
struct Request {
    run_id: String,
    generation: i64,
    selection: Selection,
    revision: Option<String>,
    serial: u64,
}
#[derive(Debug)]
struct Reply {
    request: Request,
    outcome: Result<serde_json::Value, String>,
}
struct ReadWorker {
    requests: mpsc::SyncSender<Request>,
    responses: mpsc::Receiver<Reply>,
    pending: Option<Request>,
}
impl ReadWorker {
    fn spawn(repaint: egui::Context, owned_client: Option<ControlClient>) -> Result<Self, String> {
        let (tx, rx) = mpsc::sync_channel::<Request>(1);
        let (out, received) = mpsc::sync_channel::<Reply>(1);
        std::thread::Builder::new()
            .name("ifm-backtesting-results-observer".into())
            .spawn(move || {
                let client = owned_client
                    .map(Ok)
                    .unwrap_or_else(ControlClient::from_environment);
                let mut next = Instant::now();
                let mut pending_reply = None;
                loop {
                    if let Some(reply) = pending_reply.take() {
                        match out.try_send(reply) {
                            Ok(()) => repaint.request_repaint(),
                            Err(mpsc::TrySendError::Full(reply)) => pending_reply = Some(reply),
                            Err(mpsc::TrySendError::Disconnected(_)) => break,
                        }
                    }
                    let remaining = next.saturating_duration_since(Instant::now());
                    let wait = if remaining.is_zero() {
                        Duration::from_millis(50)
                    } else {
                        remaining.min(Duration::from_millis(50))
                    };
                    let request = match rx.recv_timeout(wait) {
                        Ok(request) => request,
                        Err(mpsc::RecvTimeoutError::Timeout) => continue,
                        Err(mpsc::RecvTimeoutError::Disconnected) => break,
                    };
                    let mut newest = request;
                    while let Ok(request) = rx.try_recv() {
                        newest = request;
                    }
                    // Rapid selections never accelerate physical network requests.
                    if Instant::now() < next {
                        std::thread::sleep(next.saturating_duration_since(Instant::now()));
                        while let Ok(request) = rx.try_recv() {
                            newest = request;
                        }
                    }
                    next = Instant::now() + POLL;
                    let result = match &client {
                        Ok(client) => client
                            .for_retained(&newest.run_id, newest.generation)
                            .and_then(|client| {
                                newest
                                    .selection
                                    .route(&newest.run_id)
                                    .and_then(|mut route| {
                                        if let Some(revision) = &newest.revision {
                                            if !sha(revision) {
                                                return Err(
                                                    "Invalid Results publication revision.".into(),
                                                );
                                            }
                                            route.push_str(&format!("&revision={revision}"));
                                        }
                                        client.request("GET", &route, None)
                                    })
                            }),
                        Err(error) => Err(error.clone()),
                    };
                    // At most one queued and one latest pending response; never waits on UI consumption.
                    let reply = Reply {
                        request: newest,
                        outcome: result,
                    };
                    match out.try_send(reply) {
                        Ok(()) => repaint.request_repaint(),
                        Err(mpsc::TrySendError::Full(reply)) => pending_reply = Some(reply),
                        Err(mpsc::TrySendError::Disconnected(_)) => break,
                    }
                }
            })
            .map_err(|_| "Cannot create the bounded Results observer thread.".to_string())?;
        Ok(Self {
            requests: tx,
            responses: received,
            pending: None,
        })
    }
    fn submit(&mut self, request: Request) {
        self.pending = Some(request);
        self.flush();
    }
    fn flush(&mut self) {
        if let Some(request) = self.pending.take() {
            match self.requests.try_send(request) {
                Ok(()) => {}
                Err(mpsc::TrySendError::Full(request)) => self.pending = Some(request),
                Err(mpsc::TrySendError::Disconnected(_)) => {}
            }
        }
    }
}

fn metrics(ui: &mut egui::Ui, values: &Metrics, id: &str) {
    egui::Grid::new(("backtesting-results-metrics", id))
        .num_columns(2)
        .striped(true)
        .show(ui, |ui| {
            for (key, label) in METRICS {
                ui.label(label);
                if let Some(metric) = values.get(key) {
                    ui.label(metric.display()).on_hover_text(&metric.basis);
                } else {
                    ui.label("Unavailable — metric not published");
                }
                ui.end_row();
            }
        });
    ui.small("Period totals and closed-round-trip totals use the published basis. Closed-equity drawdown is not tick-exact intratrade drawdown. Missing statistics are never inferred from charts.");
}

fn application_metrics(ui: &mut egui::Ui, values: &Metrics) {
    let pairs = super::research::metric_pairs(ui.available_width());
    egui::Grid::new("application-position-summary").num_columns(pairs * 2).striped(true).show(ui, |ui| {
        for (index, (key, label)) in [
            ("openedPositions", "Opened positions"), ("closedTrades", "Fully closed positions"),
            ("openQuantity", "Open quantity"), ("grossPnlUsd", "Gross P&L USD"),
            ("feesUsd", "Commissions / fees USD"), ("netPnlUsd", "Net P&L USD"),
        ].into_iter().enumerate() {
            ui.label(label);
            if let Some(value) = values.get(key) { ui.label(value.display()).on_hover_text(&value.basis); }
            else { ui.label("Unavailable — not published"); }
            if (index + 1) % pairs == 0 { ui.end_row(); }
        }
        if 6 % pairs != 0 { ui.end_row(); }
    });
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Node {
    pub key: String,
    pub label: String,
    pub kind: String,
    pub period: String,
    pub start_utc: String,
    pub end_exclusive_utc: String,
    pub has_children: bool,
    pub position_count: u32,
    pub metrics: Metrics,
}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Position {
    pub position_id: String,
    pub trade_id: String,
    pub execution_attempt_id: String,
    pub policy: String,
    pub contract_id: String,
    pub side: String,
    pub status: String,
    pub quantity: i64,
    pub open_quantity: i64,
    pub opened_at_utc: String,
    pub closed_at_utc: Option<String>,
    pub entry_value_date: String,
    pub close_value_date: Option<String>,
    pub metrics: Metrics,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub execution_context: Option<super::execution_grid::ExecutionContext>,
}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct IndexPage {
    pub version: u32,
    pub scope: Scope,
    pub availability: String,
    pub availability_reason: Option<String>,
    pub metrics: Metrics,
    pub nodes: Vec<Node>,
    pub next_cursor: Option<String>,
}
/// Exact frozen business interval supplied by the Results owner, not inferred exchange hours.
#[derive(Clone, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct SelectedDayInterval {
    pub value_date: String,
    pub start_utc: String,
    pub end_exclusive_utc: String,
}
impl SelectedDayInterval {
    fn valid(&self, period: &str, through: &str) -> bool {
        let date = chrono::NaiveDate::parse_from_str(&self.value_date, "%Y-%m-%d").ok();
        if self.value_date.len() != 10 || date.is_none_or(|date| date.format("%Y-%m-%d").to_string() != self.value_date)
            || !(period == "run" || matches!(period.len(),4|7|10) && self.value_date.starts_with(period))
            || self.start_utc.len() > 64 || self.end_exclusive_utc.len() > 64 { return false; }
        let utc = |value: &str| chrono::DateTime::parse_from_rfc3339(value).ok().filter(|at| at.offset().local_minus_utc() == 0);
        match (utc(&self.start_utc), utc(&self.end_exclusive_utc), utc(through)) {
            (Some(start), Some(end), Some(through)) => start < end && start <= through,
            _ => false,
        }
    }
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PositionPage {
    pub version: u32,
    pub scope: Scope,
    pub availability: String,
    pub availability_reason: Option<String>,
    pub period: String,
    pub state: String,
    pub metrics: Metrics,
    pub positions: Vec<Position>,
    pub next_cursor: Option<String>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub selected_day_interval: Option<SelectedDayInterval>,
}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Fill {
    pub execution_fill_id: String,
    pub execution_attempt_id: String,
    pub component_id: String,
    pub trade_leg_id: String,
    pub external_execution_id: String,
    pub contract_id: String,
    pub role: String,
    pub signed_quantity: i64,
    pub price: String,
    pub commission_usd: String,
    pub filled_at_utc: String,
}
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Detail {
    pub version: u32,
    pub scope: Scope,
    pub availability: String,
    pub availability_reason: Option<String>,
    pub period: String,
    pub position: Position,
    pub decision_id: String,
    pub opening_workflow_id: String,
    pub detector_policy: String,
    pub cash_multiplier: String,
    pub as_of_utc: String,
    pub fills: Vec<Fill>,
    pub coverage: BTreeMap<String, String>,
}
#[derive(Clone)]
enum Page {
    Index(Arc<IndexPage>),
    Positions(Arc<PositionPage>),
    Detail(Arc<Detail>),
}
impl Page {
    fn scope(&self) -> &Scope {
        match self {
            Self::Index(p) => &p.scope,
            Self::Positions(p) => &p.scope,
            Self::Detail(p) => &p.scope,
        }
    }
    fn parse(query: &Selection, value: serde_json::Value) -> Result<Self, String> {
        if serde_json::to_vec(&value)
            .map_err(|_| "Invalid Results JSON.")?
            .len()
            > MAX_PAGE_BYTES
        {
            return Err("Results page exceeds its display bound.".into());
        }
        let page = match query {
            Selection::Index(_, _) => Self::Index(Arc::new(
                serde_json::from_value(value).map_err(|_| "Invalid Results index contract.")?,
            )),
            Selection::Positions(_, _, _) => Self::Positions(Arc::new(
                serde_json::from_value(value).map_err(|_| "Invalid Results positions contract.")?,
            )),
            Selection::Detail(_, _) => Self::Detail(Arc::new(
                serde_json::from_value(value).map_err(|_| "Invalid Results details contract.")?,
            )),
        };
        let scope = page.scope();
        if [&scope.request_sha256, &scope.target_registry_sha256]
            .iter()
            .any(|value| !sha(value))
        {
            return Err("Invalid Results frozen input scope.".into());
        }
        if uuid::Uuid::parse_str(&scope.run_id).is_err()
            || scope.generation <= 0
            || !sha(&scope.revision)
            || !sha(&scope.source_manifest_sha256)
            || !sha(&scope.strategy_preset_sha256)
        {
            return Err("Invalid Results publication scope.".into());
        }
        match (&page, query) {
            (Self::Index(p), _) => {
                if p.version != 1
                    || p.nodes.len() > PAGE_LIMIT
                    || !unique(p.nodes.iter().map(|n| n.key.as_str()))
                    || p.nodes
                        .iter()
                        .any(|node| !matches!(node.kind.as_str(), "Year" | "Month" | "Day"))
                    || !matches!(
                        p.availability.as_str(),
                        "Ready" | "AwaitingCommittedResultsSnapshot" | "NoCoverage"
                    )
                {
                    return Err("Invalid bounded Results index.".into());
                }
            }
            (Self::Positions(p), Selection::Positions(period, state, _)) => {
                if p.version != 1
                    || !available(&p.availability)
                    || p.period != *period
                    || p.state != state.wire()
                    || p.selected_day_interval.as_ref().is_some_and(|interval| !interval.valid(&p.period, &p.scope.through_logical_utc))
                    || p.positions.iter().any(|position| {
                        position
                            .execution_context
                            .as_ref()
                            .is_some_and(|context| !context.valid())
                    })
                    || p.positions.len() > PAGE_LIMIT
                    || !unique(p.positions.iter().map(|n| n.position_id.as_str()))
                {
                    return Err("Results position filter or bound differs.".into());
                }
            }
            (Self::Detail(p), Selection::Detail(id, period)) => {
                if p.version != 1
                    || !available(&p.availability)
                    || p.period != *period
                    || p.position.position_id != *id
                    || p.position
                        .execution_context
                        .as_ref()
                        .is_some_and(|context| !context.valid())
                    || p.fills.len() > 512
                    || !unique(p.fills.iter().map(|n| n.execution_fill_id.as_str()))
                {
                    return Err("Results position detail scope differs.".into());
                }
            }
            _ => return Err("Results page kind differs.".into()),
        }
        Ok(page)
    }
}
fn available(value: &str) -> bool {
    matches!(
        value,
        "Ready" | "AwaitingCommittedResultsSnapshot" | "NoCoverage"
    )
}
fn awaiting_snapshot(error: &str) -> bool {
    error == "HTTP 503: BACKTEST.RESULTS.AWAITING_COMMITTED_SNAPSHOT"
}
fn sha(value: &str) -> bool {
    value.len() == 64
        && value
            .bytes()
            .all(|b| b.is_ascii_digit() || (b'a'..=b'f').contains(&b))
}
fn unique<'a>(values: impl Iterator<Item = &'a str>) -> bool {
    let mut seen = std::collections::BTreeSet::new();
    values
        .into_iter()
        .all(|v| !v.is_empty() && v.len() <= MAX_TEXT && seen.insert(v))
}

#[derive(Default)]
pub struct ResultsWorkspace {
    identity: Option<(String, i64)>,
    owned_client: Option<ControlClient>,
    worker: Option<ReadWorker>,
    serial: u64,
    pages: BTreeMap<Selection, Page>,
    order: std::collections::VecDeque<Selection>,
    selected_period: String,
    selected_state: Option<PositionState>,
    selected_position: Option<String>,
    error: String,
    latest_request: Option<Request>,
    inflight: bool,
    pinned: bool,
    frozen_scope: Option<(
        String,
        String,
        String,
        String,
        serde_json::Value,
        serde_json::Value,
    )>,
    last_poll: Option<Instant>,
    expanded: std::collections::BTreeSet<String>,
    application_day: Option<String>,
    execution_columns: super::execution_grid::Columns,
}
impl ResultsWorkspace {
    pub fn set_owned_client(&mut self, client: ControlClient) {
        self.owned_client = Some(client);
        self.worker = None;
    }
    pub fn bind(&mut self, run: &str, generation: i64) {
        if self.identity.as_ref() != Some(&(run.into(), generation)) {
            self.identity = Some((run.into(), generation));
            self.pages.clear();
            self.order.clear();
            self.expanded.clear();
            self.selected_period.clear();
            self.selected_position = None;
            self.latest_request = None;
            self.inflight = false;
            self.pinned = false;
            self.frozen_scope = None;
            self.error.clear();
            self.last_poll = None;
            self.application_day = None;
        }
    }
    fn request(&mut self, selection: Selection) {
        self.request_at(selection, None);
    }
    fn request_at(&mut self, selection: Selection, revision: Option<String>) {
        let Some((run, generation)) = &self.identity else {
            return;
        };
        self.serial = self.serial.wrapping_add(1);
        let request = Request {
            run_id: run.clone(),
            generation: *generation,
            selection,
            revision,
            serial: self.serial,
        };
        self.latest_request = Some(request.clone());
        self.inflight = true;
        self.last_poll = Some(Instant::now());
        if let Some(worker) = &mut self.worker {
            worker.submit(request);
        }
    }
    // An immutable request revision fences one response; only an explicit
    // review action pins future refresh. Tree/period navigation stays live.
    fn select_detail(&mut self, id: String, revision: String) {
        self.selected_position = Some(id.clone());
        self.pinned = true;
        self.request_at(
            Selection::Detail(id, self.selected_period.clone()),
            Some(revision),
        );
    }
    fn set_review_pin(&mut self, pinned: bool) {
        let was_pinned = self.pinned;
        self.pinned = pinned;
        if was_pinned && !pinned {
            self.selected_position = None;
            let selection = if self.selected_period.is_empty() {
                Selection::Index("root".into(), None)
            } else {
                Selection::Positions(
                    self.selected_period.clone(),
                    self.selected_state.unwrap_or(PositionState::All),
                    None,
                )
            };
            self.request(selection);
        }
    }
    fn select_position_state(&mut self, state: PositionState) {
        let old = Selection::Positions(
            self.selected_period.clone(),
            self.selected_state.unwrap_or(PositionState::All),
            None,
        );
        let revision = self
            .pinned
            .then(|| {
                self.pages
                    .get(&old)
                    .map(|page| page.scope().revision.clone())
                    .or_else(|| {
                        self.latest_request
                            .as_ref()
                            .and_then(|request| request.revision.clone())
                    })
                    .or_else(|| {
                        self.pages
                            .get(&Selection::Index("root".into(), None))
                            .map(|page| page.scope().revision.clone())
                    })
            })
            .flatten();
        self.selected_state = Some(state);
        self.selected_position = None;
        self.request_at(
            Selection::Positions(self.selected_period.clone(), state, None),
            revision,
        );
    }
    fn follow_latest_selection(&self, now: Instant) -> Option<Selection> {
        if self.pinned
            || self.inflight
            || (self.pages.is_empty() && self.latest_request.is_none())
            || self.selected_position.is_some()
            || self
                .last_poll
                .is_some_and(|at| now.saturating_duration_since(at) < POLL)
        {
            return None;
        }
        let selection = if self.selected_period.is_empty() {
            Selection::Index("root".into(), None)
        } else {
            Selection::Positions(
                self.selected_period.clone(),
                self.selected_state.unwrap_or(PositionState::All),
                None,
            )
        };
        if self
            .pages
            .get(&selection)
            .is_some_and(|page| page.scope().is_terminal)
        {
            None
        } else {
            Some(selection)
        }
    }
    fn receive(&mut self) {
        let mut responses = Vec::new();
        if let Some(worker) = &mut self.worker {
            worker.flush();
            while let Ok(reply) = worker.responses.try_recv() {
                responses.push(reply);
            }
        }
        for reply in responses {
            if self.identity.as_ref()
                != Some(&(reply.request.run_id.clone(), reply.request.generation))
                || self
                    .latest_request
                    .as_ref()
                    .is_none_or(|request| request.serial != reply.request.serial)
            {
                continue;
            }
            self.inflight = false;
            match reply
                .outcome
                .and_then(|value| Page::parse(&reply.request.selection, value))
            {
                Ok(page) => {
                    if (page.scope().run_id.clone(), page.scope().generation)
                        != self.identity.clone().unwrap()
                    {
                        continue;
                    }
                    if reply
                        .request
                        .revision
                        .as_deref()
                        .is_some_and(|revision| revision != page.scope().revision)
                    {
                        self.error =
                            "Results publication revision differs from the selected snapshot."
                                .into();
                        continue;
                    }
                    if let Some(revision) = &reply.request.revision {
                        if self.pages.values().any(|prior| {
                            prior.scope().revision == *revision && prior.scope() != page.scope()
                        }) {
                            self.error = "Results source cutoff or observation scope changed within the selected immutable revision.".into();
                            continue;
                        }
                    }
                    let scope = page.scope();
                    let frozen = (
                        scope.request_sha256.clone(),
                        scope.target_registry_sha256.clone(),
                        scope.source_manifest_sha256.clone(),
                        scope.strategy_preset_sha256.clone(),
                        scope.portfolio_id.clone(),
                        scope.fund_id.clone(),
                    );
                    if self.frozen_scope.as_ref().is_some_and(|old| old != &frozen) {
                        self.error = "Results frozen input/target/portfolio scope changed.".into();
                        continue;
                    }
                    self.frozen_scope = Some(frozen);
                    let key = match reply.request.selection {
                        Selection::Index(parent, _) => Selection::Index(parent, None),
                        Selection::Positions(period, state, _) => {
                            Selection::Positions(period, state, None)
                        }
                        detail => detail,
                    };
                    self.order.retain(|old| old != &key);
                    self.order.push_back(key.clone());
                    self.pages.insert(key, page);
                    while self.order.len() > MAX_PAGES {
                        if let Some(old) = self.order.pop_front() {
                            // The root remains the route into every lazily loaded
                            // period, even after more than 32 navigation pages.
                            if old == Selection::Index("root".into(), None) {
                                self.order.push_back(old);
                                continue;
                            }
                            self.pages.remove(&old);
                        }
                    }
                    self.error.clear();
                }
                Err(error) => self.error = error,
            }
        }
    }
    pub fn draw_application(&mut self, ui: &mut egui::Ui, day: &str) {
        if chrono::NaiveDate::parse_from_str(day, "%Y-%m-%d").is_err() {
            ui.label("Waiting for the authoritative Application trading day.");
            return;
        }
        if self.application_day.as_deref() != Some(day) {
            self.application_day = Some(day.to_owned());
            self.selected_period = day.to_owned();
            self.selected_state = Some(PositionState::All);
            self.selected_position = None;
            self.pinned = false;
            self.latest_request = None;
            self.last_poll = None;
        }
        self.draw(ui);
    }
    pub fn draw(&mut self, ui: &mut egui::Ui) {
        if self.identity.is_none() {
            ui.label("No Backtesting run is selected.");
            return;
        }
        if self.worker.is_none() {
            match ReadWorker::spawn(ui.ctx().clone(), self.owned_client.clone()) {
                Ok(worker) => self.worker = Some(worker),
                Err(error) => {
                    ui.colored_label(egui::Color32::LIGHT_RED, error);
                    return;
                }
            }
        }
        self.receive();
        let root = Selection::Index("root".into(), None);
        if self.pages.is_empty() && self.latest_request.is_none() {
            let initial = self
                .application_day
                .as_ref()
                .map(|day| Selection::Positions(day.clone(), PositionState::All, None))
                .unwrap_or(root.clone());
            self.request(initial);
        }
        ui.horizontal(|ui| {
            ui.heading(if self.application_day.is_some() {
                "Executed Application positions"
            } else {
                "Results"
            });
            if ui.button("Latest snapshot").clicked() {
                self.pages.clear();
                self.order.clear();
                self.pinned = false;
                self.selected_position = None;
                let selection = self
                    .application_day
                    .as_ref()
                    .map(|day| Selection::Positions(day.clone(), PositionState::All, None))
                    .unwrap_or(root.clone());
                self.request(selection);
            }
        });
        if let Some(selection) = self.follow_latest_selection(Instant::now()) {
            self.request(selection);
        }
        let mut pinned = self.pinned;
        ui.checkbox(
            &mut pinned,
            "Pin review snapshot (uncheck to follow latest selected period)",
        );
        if pinned != self.pinned {
            self.set_review_pin(pinned);
        }
        ui.small("Read-only backend publications. Navigation cannot submit orders or acknowledge replay. All dates are CME operational value dates.");
        if !self.error.is_empty() {
            if awaiting_snapshot(&self.error) {
                ui.label("Waiting for the first committed Results snapshot…")
                    .on_hover_text(&self.error);
            } else {
                ui.colored_label(egui::Color32::LIGHT_RED, &self.error);
            }
        }
        let root_page = self.pages.get(&root).cloned();
        if self.application_day.is_none() {
            if let Some(Page::Index(page)) = root_page {
                scope_caption(ui, &page.scope);
                if !availability_caption(
                    ui,
                    &page.availability,
                    page.availability_reason.as_deref(),
                ) {
                    return;
                }
                ui.strong("Run snapshot metrics");
                metrics(ui, &page.metrics, "run");
                ui.separator();
                ui.strong("Year / month / CME day");
                let mut action = None;
                self.draw_nodes(ui, &page, "root", 0, &mut action);
                if let Some((selection, revision)) = action {
                    self.request_at(selection, Some(revision));
                }
            } else {
                ui.label("Waiting for a committed Results snapshot…");
            }
        }
        if !self.selected_period.is_empty() {
            let mut state = self.selected_state.unwrap_or(PositionState::All);
            let old = state;
            ui.horizontal(|ui| {
                ui.strong(format!("Positions — {}", self.selected_period));
                for (value, label) in [
                    (PositionState::All, "All"),
                    (PositionState::Open, "Open"),
                    (PositionState::Closed, "Closed"),
                ] {
                    ui.selectable_value(&mut state, value, label);
                }
            });
            if state != old {
                self.select_position_state(state);
            }
            let key = Selection::Positions(self.selected_period.clone(), state, None);
            if let Some(Page::Positions(page)) = self.pages.get(&key).cloned() {
                if self.application_day.is_some() { application_scope_caption(ui, &page.scope); }
                else { scope_caption(ui, &page.scope); }
                if !availability_caption(
                    ui,
                    &page.availability,
                    page.availability_reason.as_deref(),
                ) {
                    return;
                }
                if self.application_day.is_some() {
                    selected_day_interval_caption(ui, page.selected_day_interval.as_ref());
                    application_metrics(ui, &page.metrics);
                } else {
                    metrics(ui, &page.metrics, "period");
                }
                let mut detail = None;
                self.execution_columns.picker(ui);
                egui::ScrollArea::horizontal()
                    .id_salt("results-position-list")
                    .show(ui, |ui| {
                        egui::Grid::new("results-positions-grid")
                            .striped(true)
                            .show(ui, |ui| {
                                ui.strong("Position / trade details");
                                for column in &self.execution_columns.0 {
                                    ui.strong(column.label());
                                }
                                ui.end_row();
                                for position in &page.positions {
                                    if ui
                                        .selectable_label(
                                            self.selected_position.as_ref()
                                                == Some(&position.position_id),
                                            format!(
                                                "{} / {}",
                                                position.position_id, position.trade_id
                                            ),
                                        )
                                        .clicked()
                                    {
                                        detail = Some(position.position_id.clone());
                                    }
                                    for column in &self.execution_columns.0 {
                                        ui.label(super::execution_grid::cell(position, *column))
                                            .on_hover_text(super::execution_grid::tooltip(
                                                position, *column,
                                            ));
                                    }
                                    ui.end_row();
                                }
                            });
                    });
                if let Some(id) = detail {
                    self.select_detail(id, page.scope.revision.clone());
                }
                if let Some(cursor) = page.next_cursor.clone() {
                    if ui.button("Next position page").clicked() {
                        self.request_at(
                            Selection::Positions(self.selected_period.clone(), state, Some(cursor)),
                            Some(page.scope.revision.clone()),
                        );
                    }
                }
            } else {
                ui.label("Select a period to load its authoritative position page.");
            }
        }
        ui.separator();
        ui.strong("Selected position details");
        if let Some(id) = &self.selected_position {
            let key = Selection::Detail(id.clone(), self.selected_period.clone());
            if let Some(Page::Detail(page)) = self.pages.get(&key) {
                scope_caption(ui, &page.scope);
                if !availability_caption(
                    ui,
                    &page.availability,
                    page.availability_reason.as_deref(),
                ) {
                    return;
                }
                for (name, value) in [
                    ("Trade", page.position.trade_id.as_str()),
                    (
                        "Execution attempt",
                        page.position.execution_attempt_id.as_str(),
                    ),
                    ("Policy", page.position.policy.as_str()),
                    ("Decision", page.decision_id.as_str()),
                    ("Opening workflow", page.opening_workflow_id.as_str()),
                    ("Detector policy", page.detector_policy.as_str()),
                    ("Cash multiplier", page.cash_multiplier.as_str()),
                    ("Observation UTC", page.as_of_utc.as_str()),
                ] {
                    ui.label(format!("{name}: {value}"));
                }
                unsupported_entity_links_caption(ui);
                metrics(ui, &page.position.metrics, "position");
                super::execution_grid::details(ui, page.position.execution_context.as_ref());
                egui::ScrollArea::horizontal()
                    .id_salt("results-fills")
                    .show(ui, |ui| {
                        egui::Grid::new("results-fill-grid")
                            .striped(true)
                            .show(ui, |ui| {
                                for label in [
                                    "Accepted fill",
                                    "Role",
                                    "UTC",
                                    "Signed quantity",
                                    "Actual price",
                                    "Actual commission USD",
                                ] {
                                    ui.strong(label);
                                }
                                ui.end_row();
                                for fill in &page.fills {
                                    for value in [
                                        fill.execution_fill_id.clone(),
                                        fill.role.clone(),
                                        fill.filled_at_utc.clone(),
                                        fill.signed_quantity.to_string(),
                                        fill.price.clone(),
                                        fill.commission_usd.clone(),
                                    ] {
                                        ui.label(value);
                                    }
                                    ui.end_row();
                                }
                            });
                    });
                for (metric, reason) in &page.coverage {
                    ui.label(format!("{metric}: {reason}"));
                }
                egui::CollapsingHeader::new("Accepted fill provenance").show(ui, |ui| {
                    for fill in &page.fills {
                        ui.group(|ui| {
                            for (name, value) in [
                                ("Fill", fill.execution_fill_id.as_str()),
                                ("Execution attempt", fill.execution_attempt_id.as_str()),
                                ("Component", fill.component_id.as_str()),
                                ("Trade leg", fill.trade_leg_id.as_str()),
                                ("Broker execution", fill.external_execution_id.as_str()),
                                ("Contract", fill.contract_id.as_str()),
                            ] {
                                ui.label(format!("{name}: {value}"));
                            }
                        });
                    }
                });
            } else {
                ui.label("Waiting for the selected position's scoped details…");
            }
        } else {
            ui.label("Select an actual open or closed position above.");
        }
    }
    fn draw_nodes(
        &mut self,
        ui: &mut egui::Ui,
        page: &IndexPage,
        parent: &str,
        depth: usize,
        action: &mut Option<(Selection, String)>,
    ) {
        for node in &page.nodes {
            ui.horizontal(|ui| {
                ui.add_space((depth * 16) as f32);
                let label = format!(
                    "{} {}",
                    if self.expanded.contains(&node.period) {
                        "▾"
                    } else if node.has_children {
                        "▸"
                    } else {
                        "•"
                    },
                    node.label
                );
                if ui
                    .selectable_label(self.selected_period == node.period, label)
                    .clicked()
                {
                    self.selected_period = node.period.clone();
                    self.selected_position = None;
                    if node.has_children {
                        self.expanded.insert(node.period.clone());
                        *action = Some((
                            Selection::Index(node.period.clone(), None),
                            page.scope.revision.clone(),
                        ));
                    } else {
                        *action = Some((
                            Selection::Positions(
                                node.period.clone(),
                                self.selected_state.unwrap_or(PositionState::All),
                                None,
                            ),
                            page.scope.revision.clone(),
                        ));
                    }
                }
                if node.has_children && ui.small_button("Positions").clicked() {
                    self.selected_period = node.period.clone();
                    self.selected_position = None;
                    *action = Some((
                        Selection::Positions(
                            node.period.clone(),
                            self.selected_state.unwrap_or(PositionState::All),
                            None,
                        ),
                        page.scope.revision.clone(),
                    ));
                }
            });
            if node.kind == "Day" && self.selected_period == node.period {
                for (state, label) in [
                    (PositionState::Open, "Open positions"),
                    (PositionState::Closed, "Closed positions"),
                ] {
                    ui.horizontal(|ui| {
                        ui.add_space(((depth + 1) * 16) as f32);
                        if ui
                            .selectable_label(self.selected_state == Some(state), label)
                            .clicked()
                        {
                            self.selected_state = Some(state);
                            self.selected_position = None;
                            *action = Some((
                                Selection::Positions(node.period.clone(), state, None),
                                page.scope.revision.clone(),
                            ));
                        }
                    });
                }
            }
            if self.expanded.contains(&node.period) && depth < 2 {
                if let Some(Page::Index(child)) = self
                    .pages
                    .get(&Selection::Index(node.period.clone(), None))
                    .cloned()
                {
                    if child.scope.revision == page.scope.revision {
                        self.draw_nodes(ui, &child, &node.period, depth + 1, action);
                    } else {
                        ui.small("Older child snapshot — select this period to reload.");
                    }
                } else {
                    ui.small("Select this period to load its bounded page.");
                }
            }
        }
        if let Some(cursor) = &page.next_cursor {
            if ui.button("Next period page").clicked() {
                let parent = parent.to_owned();
                *action = Some((
                    Selection::Index(parent, Some(cursor.clone())),
                    page.scope.revision.clone(),
                ));
            }
        }
    }
}
fn availability_caption(ui: &mut egui::Ui, availability: &str, reason: Option<&str>) -> bool {
    if let Some(reason) = reason.filter(|value| !value.trim().is_empty()) {
        ui.label(format!("Snapshot qualification: {reason}"));
    }
    if availability != "Ready" {
        ui.label(availability);
        if reason.is_none_or(|value| value.trim().is_empty()) {
            ui.label("Coverage not published");
        }
        return false;
    }
    true
}

fn eastern_interval_time(value: &str) -> Option<String> {
    chrono::DateTime::parse_from_rfc3339(value).ok().map(|at| at.with_timezone(&chrono_tz::America::New_York).format("%Y-%m-%d %H:%M:%S%.f %Z").to_string())
}
fn selected_day_interval_caption(ui: &mut egui::Ui, interval: Option<&SelectedDayInterval>) {
    let Some(interval) = interval else {
        ui.small("Recorded business interval: Unavailable — exact selected-day bounds were not published.");
        return;
    };
    ui.small(format!("Recorded business interval • CME {} • ET [{}, {})", interval.value_date,
        eastern_interval_time(&interval.start_utc).unwrap_or_else(|| "Unavailable".into()),
        eastern_interval_time(&interval.end_exclusive_utc).unwrap_or_else(|| "Unavailable".into())))
        .on_hover_text("ET is America/New_York with DST. Frozen source business bounds, not inferred full exchange-session hours.");
    ui.small(format!("UTC [{}, {}) • end exclusive", interval.start_utc, interval.end_exclusive_utc));
}
fn unsupported_entity_links_caption(ui: &mut egui::Ui) {
    ui.small("Individual accepted fills are shown below. Separate workflow/order/fill-event/position-event/ledger navigation is unsupported in this view; identifiers are provenance, not links.");
}

fn application_scope_caption(ui: &mut egui::Ui, scope: &Scope) {
    ui.small(format!("Run {} / gen {} • financial rev {} • as of UTC {}", scope.run_id, scope.generation, scope.financial_revision, scope.through_logical_utc)).on_hover_text(format!("Publication revision {}", scope.revision));
    egui::CollapsingHeader::new("Publication provenance and coverage").default_open(false).show(ui, |ui| { scope_caption(ui, scope); });
}

fn scope_caption(ui: &mut egui::Ui, scope: &Scope) {
    ui.small(format!(
        "Run {} / generation {} · publication cutoff UTC {} · financial revision {} · publication {}",
        scope.run_id,
        scope.generation,
        scope.through_logical_utc,
        scope.financial_revision,
        scope.revision
    ));
    ui.small(&scope.consistency_basis);
    ui.small(format!(
        "Independent source read UTC: {} through {}",
        scope.source_read_started_utc, scope.source_read_ended_utc
    ));
    for (key, reason) in &scope.coverage {
        ui.small(format!("{key}: {reason}"));
    }
}

/// Controller-scoped GET-only route check. Details are one URI-escaped typed ID, never an arbitrary path.
pub(super) fn route_allowed(run_id: &str, path: &str) -> bool {
    let base = format!("/api/backtesting/runs/{run_id}/results");
    if path == base || path == format!("{base}/positions") {
        return true;
    }
    let prefix = format!("{base}/positions/");
    path.strip_prefix(&prefix).is_some_and(|id| {
        !id.is_empty()
            && id.len() <= MAX_TEXT
            && id
                .bytes()
                .all(|b| b.is_ascii_alphanumeric() || matches!(b, b'-' | b'_' | b'.' | b'~' | b'%'))
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn ready_prefix_qualification_is_visible_without_suppressing_the_ready_page() {
        let reason = "LastQualifiedCommittedPrefix_NotFinalReconciliation";
        let context = egui::Context::default();
        let output = context.run(egui::RawInput::default(), |ctx| {
            egui::CentralPanel::default().show(ctx, |ui| {
                assert!(availability_caption(ui, "Ready", Some(reason)));
                ui.label("Authoritative metrics remain available");
            });
        });
        let labels: Vec<_> = output
            .shapes
            .iter()
            .filter_map(|shape| match &shape.shape {
                egui::epaint::Shape::Text(text) => Some(text.galley.text().to_owned()),
                _ => None,
            })
            .collect();
        assert!(
            labels
                .iter()
                .any(|label| label == &format!("Snapshot qualification: {reason}"))
        );
        assert!(
            labels
                .iter()
                .any(|label| label == "Authoritative metrics remain available")
        );
        assert!(!labels.iter().any(|label| label == "Completed"));
    }

    #[test]
    fn application_scope_keeps_raw_coverage_collapsed_and_summary_uses_two_rows_on_wide_layout() {
        let ctx = egui::Context::default();
        let mut owner_scope = scope();
        owner_scope.coverage.insert("PrivateRawCoverageMarker".into(), "Detailed source guard explanation".into());
        let mut values = Metrics::new();
        for key in ["openedPositions", "closedTrades", "openQuantity", "grossPnlUsd", "feesUsd", "netPnlUsd"] {
            values.insert(key.into(), Metric { value: Some("1".into()), unit: "count".into(), basis: "Owner published".into(), unavailable_reason: None });
        }
        let output = ctx.run(egui::RawInput { screen_rect: Some(egui::Rect::from_min_size(egui::Pos2::ZERO, egui::vec2(1280.0,800.0))), ..Default::default() }, |ctx| {
            egui::CentralPanel::default().show(ctx, |ui| { application_scope_caption(ui, &owner_scope); application_metrics(ui, &values); });
        });
        let text: Vec<_> = output.shapes.iter().filter_map(|shape| match &shape.shape { egui::Shape::Text(text) => Some((text.galley.text().to_owned(), text.pos.y)), _ => None }).collect();
        assert!(!text.iter().any(|(text,_)| text.contains("PrivateRawCoverageMarker")));
        assert!(text.iter().any(|(text,_)| text.contains(&owner_scope.run_id)));
        let label_y = |label: &str| text.iter().find(|(text,_)| text == label).unwrap().1;
        assert_eq!(label_y("Opened positions"),label_y("Fully closed positions"));
        assert_eq!(label_y("Opened positions"),label_y("Open quantity"));
        assert_eq!(label_y("Gross P&L USD"),label_y("Net P&L USD"));
        assert!(label_y("Gross P&L USD") > label_y("Opened positions"));
        assert_eq!(values["openedPositions"].value.as_deref(),Some("1"));
    }

    fn selected_day_interval_page() -> PositionPage {
        PositionPage { version: 1, scope: scope(), availability: "Ready".into(), availability_reason: None,
            period: "2026-11-04".into(), state: "all".into(), metrics: Metrics::new(), positions: vec![], next_cursor: None,
            selected_day_interval: Some(SelectedDayInterval { value_date: "2026-11-04".into(), start_utc: "2026-11-03T23:05:00.1234567Z".into(), end_exclusive_utc: "2026-11-04T22:00:00Z".into() }) }
    }
    fn painted_labels(draw: impl FnOnce(&mut egui::Ui)) -> Vec<String> {
        let ctx = egui::Context::default();
        let mut draw = Some(draw);
        let output = ctx.run(egui::RawInput { screen_rect: Some(egui::Rect::from_min_size(egui::Pos2::ZERO,egui::vec2(1800.0,900.0))), ..Default::default() }, |ctx| {
            egui::CentralPanel::default().show(ctx, |ui| { draw.take().unwrap()(ui); });
        });
        output.shapes.iter().filter_map(|shape| match &shape.shape { egui::Shape::Text(text) => Some(text.galley.text().to_owned()), _ => None }).collect()
    }
    #[test]
    fn selected_day_interval_uses_exact_owner_utc_and_dst_aware_eastern_without_calendar_inference() {
        let page = selected_day_interval_page();
        let interval = page.selected_day_interval.as_ref().unwrap();
        assert!(Page::parse(&Selection::Positions(page.period.clone(),PositionState::All,None),serde_json::to_value(&page).unwrap()).is_ok());
        let labels = painted_labels(|ui| selected_day_interval_caption(ui,Some(interval)));
        assert!(labels.iter().any(|text| text.contains("CME 2026-11-04") && text.contains("2026-11-03 18:05:00.123456700 EST") && text.contains("2026-11-04 17:00:00 EST")));
        assert!(labels.iter().any(|text| text.contains(&interval.start_utc) && text.contains(&interval.end_exclusive_utc) && text.contains("end exclusive")));
        assert_eq!(eastern_interval_time("2026-07-05T22:00:00Z").as_deref(),Some("2026-07-05 18:00:00 EDT"));
        assert_eq!(eastern_interval_time("2026-07-06T17:00:00Z").as_deref(),Some("2026-07-06 13:00:00 EDT"));
    }
    #[test]
    fn selected_day_interval_accepts_known_future_end_and_singleton_run_or_period_without_relabeling() {
        let mut page = selected_day_interval_page();
        assert!(page.selected_day_interval.as_ref().unwrap().end_exclusive_utc > page.scope.through_logical_utc);
        for period in ["run","2026","2026-11","2026-11-04"] {
            page.period = period.into();
            assert!(Page::parse(&Selection::Positions(period.into(),PositionState::All,None),serde_json::to_value(&page).unwrap()).is_ok());
            assert_eq!(page.selected_day_interval.as_ref().unwrap().value_date,"2026-11-04");
        }
    }
    #[test]
    fn selected_day_interval_rejects_foreign_date_non_utc_reversed_or_unobserved_start() {
        let base = selected_day_interval_page();
        for interval in [
            SelectedDayInterval { value_date:"2026-11-05".into(), ..base.selected_day_interval.clone().unwrap() },
            SelectedDayInterval { value_date:"2026-02-30".into(), ..base.selected_day_interval.clone().unwrap() },
            SelectedDayInterval { start_utc:"2026-11-03T23:05:00-05:00".into(), ..base.selected_day_interval.clone().unwrap() },
            SelectedDayInterval { end_exclusive_utc:"2026-11-03T22:00:00Z".into(), ..base.selected_day_interval.clone().unwrap() },
            SelectedDayInterval { start_utc:"2026-11-04T21:30:00Z".into(), ..base.selected_day_interval.clone().unwrap() },
            SelectedDayInterval { start_utc:"not-a-timestamp".into(), ..base.selected_day_interval.clone().unwrap() },
        ] {
            let mut page = base.clone();page.selected_day_interval=Some(interval);
            assert!(Page::parse(&Selection::Positions(page.period.clone(),PositionState::All,None),serde_json::to_value(&page).unwrap()).is_err());
        }
    }
    #[test]
    fn selected_day_interval_legacy_absence_stays_unavailable_and_null_field_is_not_added() {
        let mut page = selected_day_interval_page();page.selected_day_interval=None;
        let value = serde_json::to_value(&page).unwrap();assert!(value.get("selectedDayInterval").is_none());
        assert!(Page::parse(&Selection::Positions(page.period.clone(),PositionState::All,None),value).is_ok());
        let labels = painted_labels(|ui| selected_day_interval_caption(ui,None));
        assert!(labels.iter().any(|text| text.contains("Unavailable") && text.contains("not published")));
        assert!(!labels.iter().any(|text| text.contains("17:00")));
    }
    #[test]
    fn selected_day_interval_foreign_scope_or_revision_cannot_replace_current_page() {
        for mismatch in 0..3 {
            let (mut workspace, requests, responses) = live_selected_period();
            let selection = Selection::Positions("2026-11-04".into(),PositionState::All,None);
            workspace.request_at(selection.clone(),Some(scope().revision));let request=requests.try_recv().unwrap();
            let mut page = selected_day_interval_page();
            match mismatch { 0=>page.scope.run_id=uuid::Uuid::new_v4().to_string(),1=>page.scope.generation+=1,_=>page.scope.revision="f".repeat(64) }
            if mismatch == 2 { assert_ne!(page.scope.revision,scope().revision); }
            responses.send(Reply{request,outcome:Ok(serde_json::to_value(page).unwrap())}).unwrap();workspace.receive();
            if mismatch == 2 { assert!(workspace.error.contains("revision differs")); }
            else { assert!(workspace.error.is_empty(), "Late foreign scopes are ignored without replacing the current view"); }
            let Page::Positions(retained)=workspace.pages.get(&selection).unwrap() else {panic!("expected retained page")};
            assert_eq!(retained.scope.run_id,scope().run_id);
            assert_eq!(retained.scope.generation,scope().generation);
            assert_eq!(retained.scope.revision,scope().revision);
            assert!(retained.selected_day_interval.is_none());
        }
    }
    #[test]
    fn unsupported_entity_navigation_is_explicit_without_fake_links_or_missing_fill_evidence() {
        let labels=painted_labels(unsupported_entity_links_caption);
        assert!(labels.iter().any(|text| text.contains("accepted fills are shown below") && text.contains("unsupported") && text.contains("provenance, not links")));
    }

    #[test]
    fn selected_day_interval_actual_csharp_web_response_preserves_original_source_bounds_and_accounting() {
        use sha2::{Digest,Sha256};
        let bytes=include_bytes!("../../../test-support/ApplicationSelectedDayIntervalFixtures/positions.json");
        let proof:serde_json::Value=serde_json::from_str(include_str!("../../../test-support/ApplicationSelectedDayIntervalFixtures/wire-file-proof.json")).unwrap();
        assert_eq!(proof["files"][0]["sha256"],format!("{:x}",Sha256::digest(bytes)));
        let value:serde_json::Value=serde_json::from_slice(bytes).unwrap();
        let Page::Positions(page)=Page::parse(&Selection::Positions("run".into(),PositionState::All,None),value.clone()).unwrap() else {panic!("positions page")};
        let interval=page.selected_day_interval.as_ref().unwrap();
        assert_eq!(interval.value_date,"2026-11-04");
        assert_eq!(interval.start_utc,"2026-11-04T17:55:00.1+00:00");
        assert_eq!(interval.end_exclusive_utc,"2026-11-04T18:38:00+00:00");
        assert_eq!(serde_json::to_value(page.as_ref()).unwrap(),value);
        let labels=painted_labels(|ui|selected_day_interval_caption(ui,Some(interval)));
        assert!(labels.iter().any(|text|text.contains("12:55:00.100 EST")&&text.contains("13:38:00 EST")));
        assert!(labels.iter().any(|text|text.contains(&interval.start_utc)&&text.contains(&interval.end_exclusive_utc)));
        let provenance:serde_json::Value=serde_json::from_str(include_str!("../../../test-support/ApplicationSelectedDayIntervalFixtures/fixture-provenance.json")).unwrap();
        assert_eq!(provenance["tradingFactsChanged"],false);
        assert_eq!(provenance["originalFilesChanged"],false);
    }

    fn live_selected_period() -> (
        ResultsWorkspace,
        mpsc::Receiver<Request>,
        mpsc::SyncSender<Reply>,
    ) {
        let scope = scope();
        let mut workspace = ResultsWorkspace::default();
        workspace.bind(&scope.run_id, scope.generation);
        workspace.selected_period = "2026-11-04".into();
        workspace.expanded.extend(["2026".into(), "2026-11".into()]);
        let (tx, requests) = mpsc::sync_channel(1);
        let (responses, rx) = mpsc::sync_channel(1);
        workspace.worker = Some(ReadWorker {
            requests: tx,
            responses: rx,
            pending: None,
        });
        workspace.request_at(
            Selection::Positions("2026-11-04".into(), PositionState::All, None),
            Some(scope.revision.clone()),
        );
        let request = requests.try_recv().unwrap();
        let mut live_scope = scope;
        live_scope.is_terminal = false;
        let page = PositionPage {
            version: 1,
            scope: live_scope,
            availability: "Ready".into(),
            availability_reason: None,
            period: "2026-11-04".into(),
            state: "all".into(),
            metrics: Metrics::new(),
            positions: vec![],
            next_cursor: None,
            selected_day_interval: None,
        };
        responses
            .send(Reply {
                request,
                outcome: Ok(serde_json::to_value(page).unwrap()),
            })
            .unwrap();
        workspace.receive();
        assert!(workspace.error.is_empty());
        assert!(!workspace.inflight);
        (workspace, requests, responses)
    }
    #[test]
    fn revision_fenced_day_navigation_stays_live_at_one_physical_second() {
        let (mut workspace, requests, _) = live_selected_period();
        assert!(!workspace.pinned);
        let polled = workspace.last_poll.unwrap();
        assert!(
            workspace
                .follow_latest_selection(polled + POLL - Duration::from_millis(1))
                .is_none()
        );
        let next = workspace.follow_latest_selection(polled + POLL).unwrap();
        assert_eq!(
            next,
            Selection::Positions("2026-11-04".into(), PositionState::All, None)
        );
        workspace.request(next);
        let request = requests.try_recv().unwrap();
        assert_eq!(request.revision, None);
        assert_eq!(request.run_id, scope().run_id);
        assert_eq!(request.generation, scope().generation);
        assert!(
            workspace
                .follow_latest_selection(polled + POLL + POLL)
                .is_none()
        );
    }
    #[test]
    fn explicit_review_pin_survives_revision_fenced_navigation() {
        let (mut workspace, _, _) = live_selected_period();
        workspace.pinned = true;
        workspace.request_at(
            Selection::Index("2026-11".into(), None),
            Some(scope().revision),
        );
        workspace.inflight = false;
        assert!(workspace.pinned);
        assert!(
            workspace
                .follow_latest_selection(workspace.last_poll.unwrap() + POLL + POLL)
                .is_none()
        );
    }
    #[test]
    fn selecting_position_details_explicitly_pins_the_exact_revision() {
        let (mut workspace, requests, _) = live_selected_period();
        workspace.select_detail("Position/ES:1001".into(), scope().revision.clone());
        let request = requests.try_recv().unwrap();
        assert!(workspace.pinned);
        assert_eq!(
            request.selection,
            Selection::Detail("Position/ES:1001".into(), "2026-11-04".into())
        );
        assert_eq!(request.revision, Some(scope().revision));
        workspace.bind(&scope().run_id, scope().generation + 1);
        assert!(!workspace.pinned);
        assert!(workspace.selected_position.is_none());
        assert!(workspace.pages.is_empty());
    }

    #[test]
    fn unpin_latest_response_replaces_the_actual_displayed_day_page() {
        let (mut workspace, requests, responses) = live_selected_period();
        workspace.select_detail("Position/ES:1001".into(), scope().revision.clone());
        let old_detail = requests.try_recv().unwrap();
        workspace.set_review_pin(false);
        let latest = requests.try_recv().unwrap();
        assert!(!workspace.pinned);
        assert!(workspace.selected_position.is_none());
        assert!(latest.serial > old_detail.serial);
        assert_eq!(latest.revision, None);
        let mut current_scope = scope();
        current_scope.is_terminal = false;
        current_scope.revision = "f".repeat(64);
        current_scope.through_logical_utc = "2026-11-04T21:00:30Z".into();
        let mut current_metrics = Metrics::new();
        current_metrics.insert(
            "netPnlUsd".into(),
            Metric {
                value: Some("373.00".into()),
                unit: "USD".into(),
                basis: "Actual pinned journal".into(),
                unavailable_reason: None,
            },
        );
        let page = PositionPage {
            version: 1,
            scope: current_scope.clone(),
            availability: "Ready".into(),
            availability_reason: None,
            period: "2026-11-04".into(),
            state: "all".into(),
            metrics: current_metrics,
            positions: vec![],
            next_cursor: None,
            selected_day_interval: None,
        };
        responses
            .send(Reply {
                request: latest,
                outcome: Ok(serde_json::to_value(page).unwrap()),
            })
            .unwrap();
        workspace.receive();
        let displayed = workspace
            .pages
            .get(&Selection::Positions(
                workspace.selected_period.clone(),
                workspace.selected_state.unwrap_or(PositionState::All),
                None,
            ))
            .unwrap();
        assert_eq!(displayed.scope(), &current_scope);
        let Page::Positions(displayed) = displayed else {
            panic!("Expected displayed day positions")
        };
        assert_eq!(
            displayed.metrics["netPnlUsd"].value.as_deref(),
            Some("373.00")
        );
        assert!(workspace.error.is_empty());
    }
    #[test]
    fn changing_position_state_preserves_explicit_pin_revision_but_unpinned_uses_latest() {
        let (mut workspace, requests, _) = live_selected_period();
        workspace.set_review_pin(true);
        workspace.select_position_state(PositionState::Open);
        assert_eq!(
            requests.try_recv().unwrap().revision,
            Some(scope().revision)
        );
        assert!(workspace.pinned);
        workspace.set_review_pin(false);
        assert_eq!(requests.try_recv().unwrap().revision, None);
        workspace.select_position_state(PositionState::Closed);
        assert_eq!(requests.try_recv().unwrap().revision, None);
    }

    fn scope() -> Scope {
        Scope {
            run_id: "11111111-1111-1111-1111-111111111111".into(),
            generation: 1,
            request_sha256: "a".repeat(64),
            target_registry_sha256: "b".repeat(64),
            source_manifest_sha256: "c".repeat(64),
            strategy_preset_sha256: "d".repeat(64),
            portfolio_id: 1.into(),
            fund_id: 2.into(),
            revision: "e".repeat(64),
            through_logical_utc: "2026-11-04T21:00:00Z".into(),
            observed_at_utc: "2026-11-04T21:00:01Z".into(),
            financial_revision: 10,
            consistency_basis: "Committed independent owning projections".into(),
            source_read_started_utc: "2026-11-04T21:00:00Z".into(),
            source_read_ended_utc: "2026-11-04T21:00:00Z".into(),
            is_terminal: true,
            coverage: BTreeMap::new(),
        }
    }
    fn index() -> IndexPage {
        IndexPage {
            version: 1,
            scope: scope(),
            availability: "Ready".into(),
            availability_reason: None,
            metrics: Metrics::new(),
            nodes: vec![],
            next_cursor: None,
        }
    }
    #[test]
    fn missing_metrics_never_become_zero() {
        let metric = Metric {
            value: None,
            unit: "USD".into(),
            basis: "Closed equity".into(),
            unavailable_reason: Some("Missing source evidence".into()),
        };
        assert_eq!(metric.display(), "Unavailable — Missing source evidence");
    }
    #[test]
    fn actual_published_negative_decimal_is_displayed_without_recalculation() {
        let metric = Metric {
            value: Some("-200.94".into()),
            unit: "USD".into(),
            basis: "Verified closed fills".into(),
            unavailable_reason: None,
        };
        assert_eq!(metric.display(), "-200.94 USD");
    }
    #[test]
    fn detail_route_keeps_exact_period_and_escapes_typed_position_id() {
        let selection = Selection::Detail("Position/ES:1001".into(), "2026-11-04".into());
        let route = selection.route(&scope().run_id).unwrap();
        assert!(route.ends_with("Position%2FES%3A1001?period=2026-11-04"));
        assert!(route_allowed(
            &scope().run_id,
            route.split('?').next().unwrap()
        ));
        assert!(!route_allowed(&scope().run_id, "/api/backtesting/start"));
    }
    #[test]
    fn unbounded_page_and_unknown_availability_are_rejected() {
        let mut page = index();
        page.availability = "Unknown".into();
        assert!(
            Page::parse(
                &Selection::Index("root".into(), None),
                serde_json::to_value(page).unwrap()
            )
            .is_err()
        );
    }
    #[test]
    fn changing_run_generation_clears_cached_results_and_position_selection() {
        let mut workspace = ResultsWorkspace::default();
        let first = scope();
        workspace.bind(&first.run_id, 1);
        workspace.selected_position = Some("old-position".into());
        workspace.pages.insert(
            Selection::Index("root".into(), None),
            Page::Index(Arc::new(index())),
        );
        workspace.bind(&first.run_id, 2);
        assert!(workspace.pages.is_empty());
        assert!(workspace.selected_position.is_none());
        assert!(workspace.frozen_scope.is_none());
    }
    #[test]
    fn selected_position_filter_is_validated_by_real_dto_parser() {
        let page = PositionPage {
            version: 1,
            scope: scope(),
            availability: "Ready".into(),
            availability_reason: None,
            period: "2026-11-04".into(),
            state: "closed".into(),
            metrics: Metrics::new(),
            positions: vec![],
            next_cursor: None,
            selected_day_interval: None,
        };
        assert!(
            Page::parse(
                &Selection::Positions("2026-11-04".into(), PositionState::Open, None),
                serde_json::to_value(page).unwrap()
            )
            .is_err()
        );
    }
    #[test]
    fn period_node_duplicates_are_not_silently_merged() {
        let node = Node {
            key: "2026".into(),
            label: "2026".into(),
            kind: "Year".into(),
            period: "2026".into(),
            start_utc: "2026-01-01T00:00:00Z".into(),
            end_exclusive_utc: "2027-01-01T00:00:00Z".into(),
            has_children: true,
            position_count: 0,
            metrics: Metrics::new(),
        };
        let mut page = index();
        page.nodes = vec![node.clone(), node];
        assert!(
            Page::parse(
                &Selection::Index("root".into(), None),
                serde_json::to_value(page).unwrap()
            )
            .is_err()
        );
    }
    #[test]
    fn foreign_run_and_generation_responses_cannot_populate_current_results() {
        let scope = scope();
        let mut workspace = ResultsWorkspace::default();
        workspace.bind(&scope.run_id, 1);
        let (tx, _) = mpsc::sync_channel(1);
        let (out, rx) = mpsc::sync_channel(1);
        workspace.worker = Some(ReadWorker {
            requests: tx,
            responses: rx,
            pending: None,
        });
        let request = Request {
            run_id: scope.run_id.clone(),
            generation: 2,
            selection: Selection::Index("root".into(), None),
            revision: None,
            serial: 1,
        };
        workspace.latest_request = Some(request.clone());
        out.send(Reply {
            request,
            outcome: Ok(serde_json::to_value(index()).unwrap()),
        })
        .unwrap();
        workspace.receive();
        assert!(workspace.pages.is_empty());
    }
    #[test]
    fn mismatched_immutable_revision_is_rejected_without_overwriting_good_page() {
        let scope = scope();
        let mut workspace = ResultsWorkspace::default();
        workspace.bind(&scope.run_id, 1);
        let key = Selection::Index("root".into(), None);
        workspace
            .pages
            .insert(key.clone(), Page::Index(Arc::new(index())));
        let (tx, _) = mpsc::sync_channel(1);
        let (out, rx) = mpsc::sync_channel(1);
        workspace.worker = Some(ReadWorker {
            requests: tx,
            responses: rx,
            pending: None,
        });
        let request = Request {
            run_id: scope.run_id.clone(),
            generation: 1,
            selection: key.clone(),
            revision: Some("f".repeat(64)),
            serial: 1,
        };
        workspace.latest_request = Some(request.clone());
        out.send(Reply {
            request,
            outcome: Ok(serde_json::to_value(index()).unwrap()),
        })
        .unwrap();
        workspace.receive();
        assert!(workspace.error.contains("revision differs"));
        assert_eq!(
            workspace.pages.get(&key).unwrap().scope().revision,
            "e".repeat(64)
        );
    }
    #[test]
    fn command_backpressure_retains_only_newest_pending_selection_without_waiting() {
        let (tx, rx) = mpsc::sync_channel(1);
        let (_, responses) = mpsc::sync_channel(1);
        let mut worker = ReadWorker {
            requests: tx,
            responses,
            pending: None,
        };
        let request = |serial| Request {
            run_id: scope().run_id,
            generation: 1,
            selection: Selection::Index("root".into(), None),
            revision: None,
            serial,
        };
        worker.submit(request(1));
        worker.submit(request(2));
        worker.submit(request(3));
        assert_eq!(rx.try_recv().unwrap().serial, 1);
        worker.flush();
        assert_eq!(rx.try_recv().unwrap().serial, 3);
        assert!(worker.pending.is_none());
    }

    #[test]
    fn same_revision_cannot_silently_move_the_selected_source_cutoff() {
        let scope = scope();
        let mut workspace = ResultsWorkspace::default();
        workspace.bind(&scope.run_id, 1);
        let key = Selection::Index("root".into(), None);
        workspace
            .pages
            .insert(key.clone(), Page::Index(Arc::new(index())));
        let (tx, _) = mpsc::sync_channel(1);
        let (out, rx) = mpsc::sync_channel(1);
        workspace.worker = Some(ReadWorker {
            requests: tx,
            responses: rx,
            pending: None,
        });
        let request = Request {
            run_id: scope.run_id,
            generation: 1,
            selection: key.clone(),
            revision: Some(scope.revision),
            serial: 1,
        };
        workspace.latest_request = Some(request.clone());
        let mut changed = index();
        changed.scope.through_logical_utc = "2026-11-05T21:00:00Z".into();
        out.send(Reply {
            request,
            outcome: Ok(serde_json::to_value(changed).unwrap()),
        })
        .unwrap();
        workspace.receive();
        assert!(
            workspace
                .error
                .contains("cutoff or observation scope changed")
        );
        assert_eq!(
            workspace.pages[&key].scope().through_logical_utc,
            "2026-11-04T21:00:00Z"
        );
    }

    #[test]
    fn first_snapshot_503_remains_retryable_without_inventing_a_scope_or_empty_success() {
        let scope = scope();
        let mut workspace = ResultsWorkspace::default();
        workspace.bind(&scope.run_id, 1);
        let (tx, _) = mpsc::sync_channel(1);
        let (out, rx) = mpsc::sync_channel(1);
        workspace.worker = Some(ReadWorker {
            requests: tx,
            responses: rx,
            pending: None,
        });
        let request = Request {
            run_id: scope.run_id,
            generation: 1,
            selection: Selection::Index("root".into(), None),
            revision: None,
            serial: 1,
        };
        workspace.latest_request = Some(request.clone());
        workspace.inflight = true;
        out.send(Reply {
            request,
            outcome: Err("HTTP 503: BACKTEST.RESULTS.AWAITING_COMMITTED_SNAPSHOT".into()),
        })
        .unwrap();
        workspace.receive();
        assert!(!workspace.inflight);
        assert!(workspace.pages.is_empty());
        assert!(awaiting_snapshot(&workspace.error));
        assert!(workspace.latest_request.is_some());
    }

    #[test]
    fn healthy_publication_clears_current_failure_without_generating_missing_metrics() {
        let scope = scope();
        let mut workspace = ResultsWorkspace::default();
        workspace.bind(&scope.run_id, 1);
        workspace.error = "HTTP 503: BACKTEST.RESULTS.AWAITING_COMMITTED_SNAPSHOT".into();
        let (tx, _) = mpsc::sync_channel(1);
        let (out, rx) = mpsc::sync_channel(1);
        workspace.worker = Some(ReadWorker {
            requests: tx,
            responses: rx,
            pending: None,
        });
        let request = Request {
            run_id: scope.run_id,
            generation: 1,
            selection: Selection::Index("root".into(), None),
            revision: None,
            serial: 1,
        };
        workspace.latest_request = Some(request.clone());
        out.send(Reply {
            request,
            outcome: Ok(serde_json::to_value(index()).unwrap()),
        })
        .unwrap();
        workspace.receive();
        assert!(workspace.error.is_empty());
        match workspace.pages.values().next().unwrap() {
            Page::Index(page) => assert!(page.metrics.is_empty()),
            _ => panic!("Wrong page kind"),
        };
    }

    #[test]
    fn merged_navigation_cache_has_an_aggregate_page_bound() {
        let scope = scope();
        let mut workspace = ResultsWorkspace::default();
        workspace.bind(&scope.run_id, 1);
        let (tx, _) = mpsc::sync_channel(1);
        let (out, rx) = mpsc::sync_channel(1);
        workspace.worker = Some(ReadWorker {
            requests: tx,
            responses: rx,
            pending: None,
        });
        for serial in 0..=40 {
            let request = Request {
                run_id: scope.run_id.clone(),
                generation: 1,
                selection: Selection::Index(
                    if serial == 0 {
                        "root".into()
                    } else {
                        format!("year-{serial}")
                    },
                    None,
                ),
                revision: None,
                serial,
            };
            workspace.latest_request = Some(request.clone());
            out.send(Reply {
                request,
                outcome: Ok(serde_json::to_value(index()).unwrap()),
            })
            .unwrap();
            workspace.receive();
        }
        assert_eq!(workspace.pages.len(), MAX_PAGES);
        assert_eq!(workspace.order.len(), MAX_PAGES);
        assert!(
            workspace
                .pages
                .contains_key(&Selection::Index("root".into(), None))
        );
    }

    #[test]
    fn scoped_results_capability_cannot_submit_commands_or_read_a_foreign_run() {
        let scope = scope();
        let client = ControlClient::new("http://127.0.0.1:9", "a".repeat(64))
            .unwrap()
            .for_retained(&scope.run_id, 1)
            .unwrap();
        assert!(
            client
                .request("POST", "/api/backtesting/start", None)
                .unwrap_err()
                .contains("cannot submit commands")
        );
        assert!(
            client
                .request(
                    "GET",
                    "/api/backtesting/runs/22222222-2222-2222-2222-222222222222/results",
                    None
                )
                .unwrap_err()
                .contains("cannot submit commands")
        );
    }

    #[test]
    fn selector_bounds_and_control_characters_are_rejected_before_network_work() {
        assert!(encode("").is_err());
        assert!(encode("bad\nselector").is_err());
        assert!(encode(&"x".repeat(MAX_TEXT + 1)).is_err());
    }
}
