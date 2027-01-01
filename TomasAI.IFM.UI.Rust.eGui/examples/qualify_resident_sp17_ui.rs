//! Actual native eframe read-only fixture qualification; no network or trading capability.
#[path="sp17/png.rs"]mod png;
#[path="sp17/fixtures.rs"]mod fixtures;
#[path="sp17/viewer.rs"]mod viewer;
fn main()->eframe::Result{viewer::run()}
