//! Published market-price series with Eastern-time labels and symbol-specific display formatting. Charts consume backend points and bounds; they do not query providers or construct missing prices.

use crate::presentation::TradingLabelUi as _;
use eframe::egui;
use serde::{Deserialize,Serialize};
use std::collections::BTreeMap;

/// Backend chart window, optional price bounds, status, and named price series.
#[derive(Clone, Default, Deserialize, Serialize)]
#[serde(default)]
pub struct ChartSnapshot {
    /// Display-ready status supplied by the managed projection or current view state.
    pub status: String,
    /// Published lower x-axis bound in UTC Unix seconds.
    pub start: f64,
    /// Published upper x-axis bound in UTC Unix seconds.
    pub end: f64,
    /// Optional backend-supplied lower price-axis bound.
    pub minimum: Option<f64>,
    /// Optional backend-supplied upper price-axis bound.
    pub maximum: Option<f64>,
    /// Named published chart series for the selected market view.
    pub series: Vec<ChartSeries>,
}

/// One published market series with its display name, color role, and x/y points.
#[derive(Clone, Default, Deserialize, Serialize)]
#[serde(default)]
pub struct ChartSeries {
    /// Published or edited display name.
    pub name: String,
    /// Published color name/role mapped to the native palette.
    pub color: String,
    /// Published x/y chart points; time-series x values use the enclosing chart's time coordinate.
    pub points: Vec<[f64; 2]>,
}


/// Map a published series color name (for example Yellow or Fuchsia) to its native chart color, defaulting to white.
pub fn series_color(name: &str) -> egui::Color32 {
    if let Some(hex)=name.strip_prefix('#').filter(|hex|hex.len()==6) {
        if let Ok(rgb)=u32::from_str_radix(hex,16){return egui::Color32::from_rgb((rgb>>16)as u8,(rgb>>8)as u8,rgb as u8);}
    }
    match name {
        "Yellow" => egui::Color32::YELLOW,
        "Lime" => egui::Color32::GREEN,
        "Green" => egui::Color32::from_rgb(0, 128, 0),
        "Red" => egui::Color32::RED,
        "Blue" => egui::Color32::BLUE,
        "Fuchsia" => egui::Color32::from_rgb(255, 0, 255),
        "LightBlue" => egui::Color32::from_rgb(173, 216, 230),
        _ => egui::Color32::WHITE,
    }
}


/// Render the selected ES/ES-BB/VX published chart with Eastern-time axes and bounded price/time ranges.
pub fn draw(ui: &mut egui::Ui, charts: &BTreeMap<String, ChartSnapshot>, selected: &mut usize) {
    ui.horizontal(|ui| {
        for (index, name) in ["ES", "ES-BB", "VX"].iter().enumerate() {
            crate::presentation::tab_value(ui, selected, index, *name);
        }
    });
    ui.visuals_mut().widgets.noninteractive.bg_stroke =
        egui::Stroke::new(1.0_f32, egui::Color32::from_rgb(45, 45, 45));
    let name = ["ES", "ES-BB", "VX"][*selected];
    let y_axis = egui_plot::AxisHints::new_y().placement(egui_plot::HPlacement::Right);
    let y_axis = if name == "VX" { y_axis.label_spacing(0.0..=1.0) } else { y_axis };
    let chart = charts.get(name);
    if chart.is_none_or(|c| !c.status.is_empty()) {
        ui.trading_label(
            chart
                .map(|c| c.status.as_str())
                .unwrap_or("Loading market history..."),
        );
    }
    let mut plot = egui_plot::Plot::new(("market-data-chart", name))
        .height(ui.available_height().max(60.0))
        .show_background(false)
        .show_grid(true)
        .allow_drag(false)
        .allow_zoom(false)
        .allow_scroll(false)
        .custom_y_axes(vec![
            y_axis,
        ])
        .x_axis_formatter(move |mark, _| {
            chrono::DateTime::from_timestamp(mark.value as i64, 0)
                .map(|time| {
                    time.format(if name == "ES-BB" {
                        "%b %-d"
                    } else {
                        "%-I:%M:%S %p"
                    })
                    .to_string()
                })
                .unwrap_or_default()
        })
        .y_axis_formatter(move |mark, _| price_label(name, mark.value))
        .label_formatter(move |series, point| series_tooltip(name, series, point.y));
    if name != "ES-BB" {
        plot = plot.x_grid_spacer(hour_marks);
    }
    if name == "VX" {
        plot = plot.y_grid_spacer(vx_price_marks).y_axis_min_width(55.0);
    }
    if let Some(chart) = chart {
        if chart.start < chart.end {
            plot = plot.include_x(chart.start).include_x(chart.end);
        }
        if let Some(min) = chart.minimum {
            plot = plot.include_y(min);
        }
        if let Some(max) = chart.maximum {
            plot = plot.include_y(max);
        }
    }
    let graph = plot.show(ui, |plot| {
        if let Some(chart) = chart {
            if let (Some(min), Some(max)) = (chart.minimum, chart.maximum) {
                if chart.start < chart.end && min < max {
                    plot.set_plot_bounds(egui_plot::PlotBounds::from_min_max(
                        [chart.start, min],
                        [chart.end, max],
                    ));
                }
            }
            for series in &chart.series {
                let points: Vec<_> = series
                    .points
                    .iter()
                    .copied()
                    .filter(|p| p[0].is_finite() && p[1].is_finite())
                    .collect();
                if points.len() == 1 {
                    plot.points(
                        egui_plot::Points::new(&series.name, points)
                            .color(series_color(&series.color))
                            .radius(3.0_f32),
                    );
                } else {
                    plot.line(
                        egui_plot::Line::new(&series.name, points)
                            .color(series_color(&series.color))
                            .width(2.0_f32),
                    );
                }
            }
        }
    });
    ui.painter().rect_stroke(
        *graph.transform.frame(),
        0.0,
        egui::Stroke::new(1.0_f32, crate::presentation::BORDER),
        egui::StrokeKind::Inside,
    );
}


/// VX keeps both decimal places, including trailing zeros.
pub fn series_tooltip(symbol: &str, series: &str, price: f64) -> String {
    format!("{series}: {}", price_label(symbol, price))
}


/// VX keeps both decimal places, including trailing zeros.
pub fn price_label(symbol: &str, value: f64) -> String {
    match symbol {
        "VX" => format!("{value:.2}"),
        "ES-BB" => format!("{value:.0}"),
        _ => format!("{value:.2}")
            .trim_end_matches('0')
            .trim_end_matches('.')
            .to_owned(),
    }
}


/// Plot coordinates are Eastern wall-clock seconds, already converted by the bridge.
/// Anchor ticks at whole market hours instead of generic decimal-second intervals.
pub fn hour_marks(input: egui_plot::GridInput) -> Vec<egui_plot::GridMark> {
    let (start, end) = input.bounds;
    if !start.is_finite() || !end.is_finite() || end < start {
        return vec![];
    }
    let first = (start / 3600.0).ceil() * 3600.0;
    let count = (((end - first) / 3600.0).floor() + 1.0).max(0.0).min(100.0) as usize;
    (0..count)
        .map(|index| egui_plot::GridMark {
            value: first + index as f64 * 3600.0,
            step_size: 3600.0,
        })
        .collect()
}


/// One readable grid level for VX: every visible horizontal mark gets a price label.
pub fn vx_price_marks(input: egui_plot::GridInput) -> Vec<egui_plot::GridMark> {
    let (low, high) = input.bounds;
    if !low.is_finite() || !high.is_finite() || high <= low || !input.base_step_size.is_finite() { return vec![]; }
    let target = ((high - low) / 6.0).max(input.base_step_size * 3.0).max(0.01);
    let magnitude = 10.0_f64.powf(target.log10().floor());
    let step = [1.0, 2.0, 5.0, 10.0].into_iter().map(|factor| factor * magnitude)
        .find(|step| *step >= target).unwrap_or(target);
    let first = (low / step).ceil() * step;
    let count = (((high - first) / step).floor() + 1.0).clamp(0.0, 64.0) as usize;
    (0..count).map(|index| egui_plot::GridMark { value: first + index as f64 * step, step_size: step }).collect()
}
