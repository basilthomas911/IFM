//! Explicit lazy Application startup. Tab selection has no process side effects.
use super::{
    ControlClient,
    process_identity::{ProcessIdentity, same_path},
};
use std::{
    path::{Path, PathBuf},
    process::{Child, Command, Stdio},
    sync::mpsc,
    time::{Duration, Instant},
};
/// Publish before waking the event loop: no periodic polling or ownership state is introduced.
struct LifecyclePublisher<T> {
    sender: mpsc::SyncSender<T>,
    repaint: eframe::egui::Context,
}
impl<T> LifecyclePublisher<T> {
    fn send(&self, event: T) -> Result<(), mpsc::SendError<T>> {
        self.sender.send(event)?;
        self.repaint.request_repaint();
        Ok(())
    }
}
fn lifecycle_channel<T>(capacity: usize, repaint: eframe::egui::Context) -> (LifecyclePublisher<T>, mpsc::Receiver<T>) {
    let (sender, receiver) = mpsc::sync_channel(capacity);
    (LifecyclePublisher { sender, repaint }, receiver)
}

pub enum LaunchEvent {
    Spawned(Child),
    Ready(OwnedController),
    Failed(String),
}
pub struct LaunchAttempt {
    receiver: mpsc::Receiver<LaunchEvent>,
}
impl LaunchAttempt {
    pub fn start(repaint: eframe::egui::Context) -> Result<Self, String> {
        let launcher = absolute("IFM_BACKTEST_APPLICATION_LAUNCHER")?;
        let config = absolute("IFM_BACKTEST_APPLICATION_CONFIGURATION")?;
        let dotnet = absolute("IFM_BACKTEST_DOTNET")?;
        let discovery = absolute("IFM_BACKTEST_DISCOVERY")?;
        if !launcher.is_file() || !config.is_file() || !dotnet.is_file() {
            return Err(
                "Qualified Application launcher, configuration and .NET executable are required."
                    .into(),
            );
        }
        let ui_identity = ProcessIdentity::current()?;
        let expected = ConfiguredEndpoint::read(&config, &dotnet)?;
        let (publish, receiver) = lifecycle_channel(3, repaint);
        std::thread::Builder::new().name("backtesting-application-start".into()).spawn(move||{
            let previous=read_owner(&discovery);
            let command=application_command(&launcher,&config,&dotnet,std::process::id());
            let outcome=(||{
                let mut command=command?;
                let child=command.spawn().map_err(|_|"Cannot start the owning Application launcher.")?;
                let launch_identity=ProcessIdentity::child(&child);
                publish.send(LaunchEvent::Spawned(child)).map_err(|_|"Application startup observer disconnected.")?;
                let launch_identity=launch_identity?;let started=Instant::now();
                loop {
                    if !launch_identity.live(){return Err("Application launcher exited before owned controller readiness; no existing controller was adopted.".into());}
                    if read_owner(&discovery).is_some_and(|owner|Some(owner)!=previous){
                        if let Ok(binding)=owned_controller(&discovery,&launch_identity,&ui_identity,&expected){if binding.client.request("GET","/api/backtesting/status",None).is_ok_and(|status|connected_status(&status)){return Ok(binding);}}
                    }
                    if started.elapsed()>Duration::from_secs(180){return Err("Application readiness is unverified after 180 seconds; owned launcher remains responsible for shutdown.".into());}
                    std::thread::sleep(Duration::from_secs(1));
                }
            })();let _=publish.send(match outcome {Ok(client)=>LaunchEvent::Ready(client),Err(error)=>LaunchEvent::Failed(error)});
        }).map_err(|_|"Cannot create Application startup observer.")?;
        Ok(Self { receiver })
    }
    pub fn take(&self) -> Option<LaunchEvent> {
        self.receiver.try_recv().ok()
    }
}
fn absolute(name: &str) -> Result<PathBuf, String> {
    let value = std::env::var(name)
        .map_err(|_| format!("Backtesting launcher did not configure {name}."))?;
    let path = PathBuf::from(value);
    if !path.is_absolute() {
        return Err("Application launcher paths must be absolute.".into());
    }
    Ok(path)
}
fn discovery_value(path: &Path) -> Result<serde_json::Value, String> {
    if !path.is_absolute()
        || std::fs::metadata(path)
            .map_err(|_| "Application controller discovery not published.")?
            .len()
            > 64 * 1024
    {
        return Err("Invalid bounded Application discovery.".into());
    }
    serde_json::from_slice(&super::research::transport::read_bounded(
        path,
        64 * 1024,
        "Cannot read Application discovery.",
    )?)
    .map_err(|_| "Invalid Application discovery JSON.".into())
}
fn property<'a>(value: &'a serde_json::Value, key: &str) -> Option<&'a serde_json::Value> {
    value
        .as_object()?
        .iter()
        .find(|(name, _)| name.eq_ignore_ascii_case(key))
        .map(|(_, value)| value)
}
fn read_owner(path: &Path) -> Option<String> {
    property(&discovery_value(path).ok()?, "StackOwnerToken")?
        .as_str()
        .map(str::to_owned)
}
pub fn from_discovery(path: &Path) -> Result<ControlClient, String> {
    let value = discovery_value(path)?;
    client_from_value(&value)
}
fn client_from_value(value: &serde_json::Value) -> Result<ControlClient, String> {
    if property(&value, "Version").and_then(|v| v.as_i64()) != Some(1)
        || property(&value, "Mode").and_then(|v| v.as_str()) != Some("Backtesting")
        || property(&value, "StackOwnerToken")
            .and_then(|v| v.as_str())
            .is_none_or(|v| v.is_empty())
    {
        return Err("Application discovery does not prove a Backtesting controller.".into());
    }
    let url = property(&value, "BaseUrl")
        .and_then(|v| v.as_str())
        .ok_or("Application endpoint missing.")?;
    let path = property(&value, "ControlTokenPath")
        .and_then(|v| v.as_str())
        .map(Path::new)
        .filter(|p| p.is_absolute())
        .ok_or("Application capability path must be absolute.")?;
    if std::fs::metadata(path)
        .map_err(|_| "Cannot inspect private Application capability.")?
        .len()
        > 128
    {
        return Err("Invalid private Application capability.".into());
    }
    let token = String::from_utf8(super::research::transport::read_bounded(
        path,
        128,
        "Cannot read private Application capability.",
    )?)
    .map_err(|_| "Invalid private Application capability.")?;
    ControlClient::new(url, token.trim().into())
}

/// Closing is explicit, authenticated host Stop followed by the actual owning launcher join.
pub struct ShutdownAttempt {
    receiver: mpsc::Receiver<(Child, Result<(), String>)>,
}
impl ShutdownAttempt {
    pub fn start(
        mut child: Child,
        binding: Option<OwnedController>,
        repaint: eframe::egui::Context,
    ) -> Result<Self, (Child, String)> {
        match child.try_wait() {
            Ok(Some(_)) => {
                let (publish, receiver) = lifecycle_channel(1, repaint);
                let _ = publish.send((child, Ok(())));
                return Ok(Self { receiver });
            }
            Ok(None) => {}
            Err(_) => {
                return Err((
                    child,
                    "Cannot establish Application launcher process state.".into(),
                ));
            }
        }
        let binding=match binding{Some(binding)=>binding,None=>return Err((child,"Application controller ownership has not been proven; no unrelated endpoint was stopped. Wait for owned startup/exit proof.".into()))};
        if !ProcessIdentity::child(&child)
            .is_ok_and(|identity| identity.matches(&binding.launch_owner))
            || !binding.controller.live()
        {
            return Err((child,"Owned Application controller identity is no longer live; no endpoint was stopped. Launcher is retained until its exit is proven.".into()));
        }
        let stop_proof = serde_json::json!({"expectedStackOwnerToken":binding.client.stack_owner,"expectedController":binding.controller});
        let client = binding.client;
        let (publish, receiver) = lifecycle_channel(1, repaint);
        std::thread::spawn(move || {
            let result = stop_and_join(&client, &mut child, Duration::from_secs(180), &stop_proof);
            let _ = publish.send((child, result));
        });
        Ok(Self { receiver })
    }
    pub fn take(&self) -> Option<(Child, Result<(), String>)> {
        self.receiver.try_recv().ok()
    }
}

/// Builds only the supported owner command. Each path remains a separate OS argument.
pub fn application_command(
    launcher: &Path,
    configuration: &Path,
    dotnet: &Path,
    ui_pid: u32,
) -> Result<Command, String> {
    if !launcher.is_absolute()
        || !configuration.is_absolute()
        || !dotnet.is_absolute()
        || ui_pid == 0
    {
        return Err("Exact absolute Application paths and current UI PID are required.".into());
    }
    let mut command = Command::new(launcher);
    command
        .arg("--start")
        .arg(configuration)
        .arg(dotnet)
        .arg("--no-build")
        .arg("--external-ui")
        .env("IFM_BACKTEST_EXTERNAL_UI_PID", ui_pid.to_string())
        .stdin(Stdio::null())
        .stdout(Stdio::null())
        .stderr(Stdio::null());
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        command.creation_flags(0x08000000);
    }
    Ok(command)
}

fn stop_and_join(
    client: &ControlClient,
    child: &mut Child,
    budget: Duration,
    stop_proof: &serde_json::Value,
) -> Result<(), String> {
    client.request("POST", "/api/backtesting/host/stop", Some(stop_proof))?;
    let started = Instant::now();
    loop {
        if child
            .try_wait()
            .map_err(|_| "Cannot observe owned Application launcher shutdown.")?
            .is_some()
        {
            return Ok(());
        }
        if started.elapsed() > budget {
            return Err("Application shutdown is not yet proven joined; window remains open and the child is retained.".into());
        }
        std::thread::sleep(Duration::from_millis(20));
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    use std::{
        io::{Read, Write},
        net::TcpListener,
    };
    fn stub() -> (ControlClient, std::thread::JoinHandle<String>) {
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let address = listener.local_addr().unwrap();
        let worker = std::thread::spawn(move || {
            let (mut stream, _) = listener.accept().unwrap();
            stream
                .set_read_timeout(Some(Duration::from_secs(3)))
                .unwrap();
            let mut data = Vec::new();
            let mut chunk = [0; 4096];
            loop {
                let count = stream.read(&mut chunk).unwrap();
                assert!(count > 0);
                data.extend_from_slice(&chunk[..count]);
                assert!(data.len() <= 8192);
                if let Some(end) = data.windows(4).position(|part| part == b"\r\n\r\n") {
                    let headers = String::from_utf8_lossy(&data[..end]);
                    let length = headers
                        .lines()
                        .find_map(|line| {
                            line.split_once(':')
                                .filter(|(name, _)| name.eq_ignore_ascii_case("content-length"))
                                .and_then(|(_, value)| value.trim().parse::<usize>().ok())
                        })
                        .unwrap_or(0);
                    if data.len() >= end + 4 + length {
                        break;
                    }
                }
            }
            stream
                .write_all(b"HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}")
                .unwrap();
            String::from_utf8(data).unwrap()
        });
        (
            ControlClient::new(&format!("http://{address}"), "a".repeat(64)).unwrap(),
            worker,
        )
    }
    #[test]
    fn owned_child_wait_fixture() {
        if std::env::var("IFM_TEST_APPLICATION_JOIN_CHILD").as_deref() == Ok("1") {
            std::thread::sleep(Duration::from_secs(1));
        }
    }
    fn child() -> Child {
        Command::new(std::env::current_exe().unwrap())
            .args([
                "--exact",
                "backtesting::application_launcher::tests::owned_child_wait_fixture",
            ])
            .env("IFM_TEST_APPLICATION_JOIN_CHILD", "1")
            .stdout(Stdio::null())
            .stderr(Stdio::null())
            .spawn()
            .unwrap()
    }
    #[test]
    fn positively_owned_unready_controller_stays_connected_for_shutdown_not_start() {
        assert!(connected_status(
            &serde_json::json!({"mode":"Backtesting","bootstrapReady":false,"canStart":false})
        ));
        assert!(!connected_status(
            &serde_json::json!({"mode":"Development","bootstrapReady":true,"canStart":true})
        ));
    }
    #[test]
    fn pre_readiness_close_keeps_launcher_and_never_uses_foreign_discovery() {
        let mut child = child();
        let rejected = ShutdownAttempt::start(child, None, eframe::egui::Context::default());
        let (owned, error) = match rejected {
            Err(value) => value,
            Ok(_) => panic!("Unproven startup cannot stop a controller"),
        };
        child = owned;
        assert!(error.contains("ownership has not been proven"));
        assert!(child.try_wait().unwrap().is_none());
        child.wait().unwrap();
    }
    #[test]
    fn explicit_host_stop_is_authenticated_and_actual_child_joined() {
        let (client, server) = stub();
        let mut child = child();
        stop_and_join(
            &client,
            &mut child,
            Duration::from_secs(3),
            &serde_json::json!({}),
        )
        .unwrap();
        assert!(child.try_wait().unwrap().is_some());
        let request = server.join().unwrap();
        assert!(request.starts_with("POST /api/backtesting/host/stop "));
        assert!(request.contains("Authorization: Bearer "));
    }
    #[test]
    fn unjoined_shutdown_keeps_child_alive_and_never_terminates_it() {
        let (client, server) = stub();
        let mut child = child();
        assert!(
            stop_and_join(
                &client,
                &mut child,
                Duration::from_millis(5),
                &serde_json::json!({})
            )
            .is_err()
        );
        assert!(child.try_wait().unwrap().is_none());
        child.wait().unwrap();
        server.join().unwrap();
    }
    fn idle_repaint_probe() -> (eframe::egui::Context, mpsc::Receiver<()>) {
        let context = eframe::egui::Context::default();
        let (wake, receiver) = mpsc::channel();
        context.set_request_repaint_callback(move |_| { let _ = wake.send(()); });
        // Settle egui's initial/layout repaints, then simulate an idle window with no input.
        for _ in 0..4 { let _ = context.run(Default::default(), |_| {}); }
        while receiver.try_recv().is_ok() {}
        (context, receiver)
    }
    fn signal_binding() -> OwnedController {
        let identity = ProcessIdentity::current().unwrap();
        OwnedController {
            client: ControlClient::new("http://127.0.0.1:1", "a".repeat(64)).unwrap(),
            controller: identity.clone(), launch_owner: identity,
        }
    }
    #[test]
    fn delayed_spawned_publication_wakes_an_idle_ui_without_input() {
        let (context, wake) = idle_repaint_probe();
        let (publish, receiver) = lifecycle_channel(3, context);
        let sender = std::thread::spawn(move || { std::thread::sleep(Duration::from_millis(20)); publish.send(LaunchEvent::Spawned(child())).unwrap_or_else(|_| panic!("receiver retained")); });
        wake.recv_timeout(Duration::from_secs(3)).expect("Spawned must request a repaint without user input");
        let LaunchEvent::Spawned(mut child) = receiver.try_recv().unwrap() else { panic!("wrong event") };
        child.wait().unwrap(); sender.join().unwrap();
    }
    #[test]
    fn delayed_ready_publication_wakes_an_idle_ui_without_input() {
        let (context, wake) = idle_repaint_probe();
        let (publish, receiver) = lifecycle_channel(3, context);
        let sender = std::thread::spawn(move || { std::thread::sleep(Duration::from_millis(20)); publish.send(LaunchEvent::Ready(signal_binding())).unwrap_or_else(|_| panic!("receiver retained")); });
        wake.recv_timeout(Duration::from_secs(3)).expect("Ready must request a repaint without user input");
        assert!(matches!(receiver.try_recv().unwrap(), LaunchEvent::Ready(_))); sender.join().unwrap();
    }
    #[test]
    fn delayed_failed_publication_wakes_an_idle_ui_without_input() {
        let (context, wake) = idle_repaint_probe();
        let (publish, receiver) = lifecycle_channel(3, context);
        let sender = std::thread::spawn(move || { std::thread::sleep(Duration::from_millis(20)); publish.send(LaunchEvent::Failed("Owning launch rejected".into())).unwrap_or_else(|_| panic!("receiver retained")); });
        wake.recv_timeout(Duration::from_secs(3)).expect("Failed must request a repaint without user input");
        assert!(matches!(receiver.try_recv().unwrap(), LaunchEvent::Failed(reason) if reason == "Owning launch rejected")); sender.join().unwrap();
    }
    #[test]
    fn coalesced_startup_wakeup_drains_spawned_and_ready_in_one_input_free_frame() {
        let (context, wake) = idle_repaint_probe();
        let (publish, receiver) = lifecycle_channel(3, context.clone());
        publish.send(LaunchEvent::Spawned(child())).unwrap_or_else(|_| panic!("receiver retained"));
        publish.send(LaunchEvent::Ready(signal_binding())).unwrap_or_else(|_| panic!("receiver retained"));
        wake.recv_timeout(Duration::from_secs(3)).unwrap();
        let attempt = LaunchAttempt { receiver };
        let mut events = Vec::new();
        let _ = context.run(Default::default(), |_| {
            // Same nonblocking drain used by Main; coalesced repaint callbacks need no extra click.
            while let Some(event) = attempt.take() { events.push(event); }
        });
        assert_eq!(events.len(), 2);
        let LaunchEvent::Spawned(mut child) = events.remove(0) else { panic!("Spawned must retain first ownership handle") };
        assert!(matches!(events.remove(0), LaunchEvent::Ready(_)));
        assert!(attempt.take().is_none()); child.wait().unwrap();
    }
    #[test]
    fn joined_shutdown_publication_wakes_an_idle_ui_without_input() {
        let (context, wake) = idle_repaint_probe();
        let (client, server) = stub();
        let child = child();
        let binding = OwnedController { client, controller: ProcessIdentity::current().unwrap(), launch_owner: ProcessIdentity::child(&child).unwrap() };
        let attempt = ShutdownAttempt::start(child, Some(binding), context).unwrap_or_else(|_| panic!("controlled child and owner retained"));
        wake.recv_timeout(Duration::from_secs(4)).expect("Joined shutdown must wake the UI");
        let (mut child, result) = attempt.take().expect("publication precedes wake");
        assert!(result.is_ok()); assert!(child.try_wait().unwrap().is_some()); server.join().unwrap();
    }
    #[test]
    fn already_exited_shutdown_publication_also_requests_repaint() {
        let mut child = child(); child.wait().unwrap();
        let (context, wake) = idle_repaint_probe();
        let attempt = ShutdownAttempt::start(child, None, context).unwrap_or_else(|_| panic!("exited child needs no controller mutation"));
        wake.recv_timeout(Duration::from_secs(3)).expect("Synchronous joined receipt must schedule the next frame");
        assert!(attempt.take().unwrap().1.is_ok());
    }
    #[test]
    fn disconnected_lifecycle_receiver_does_not_schedule_spurious_repaints() {
        let (context, wake) = idle_repaint_probe();
        let (publish, receiver) = lifecycle_channel(1, context); drop(receiver);
        assert!(publish.send(LaunchEvent::Failed("not delivered".into())).is_err());
        assert!(wake.recv_timeout(Duration::from_millis(50)).is_err());
    }

}

#[derive(Clone)]
pub struct OwnedController {
    client: ControlClient,
    controller: ProcessIdentity,
    launch_owner: ProcessIdentity,
}
impl OwnedController {
    pub fn client(&self) -> ControlClient {
        self.client.clone()
    }
}
struct ConfiguredEndpoint {
    port: u16,
    token_path: String,
    dotnet: String,
}
impl ConfiguredEndpoint {
    fn read(path: &Path, dotnet: &Path) -> Result<Self, String> {
        let bytes = super::research::transport::read_bounded(
            path,
            1024 * 1024,
            "Cannot read Application host configuration.",
        )?;
        let value: serde_json::Value = serde_json::from_slice(&bytes)
            .map_err(|_| "Invalid Application host configuration.")?;
        let port = property(&value, "Port")
            .and_then(|value| value.as_u64())
            .and_then(|value| u16::try_from(value).ok())
            .filter(|port| *port > 0)
            .ok_or("Explicit Application port is required.")?;
        let token_path = property(&value, "ControlTokenPath")
            .and_then(|value| value.as_str())
            .filter(|path| Path::new(path).is_absolute())
            .ok_or("Explicit private Application capability path is required.")?
            .into();
        Ok(Self {
            port,
            token_path,
            dotnet: dotnet.to_string_lossy().into(),
        })
    }
}
fn decoded_identity(value: &serde_json::Value, key: &str) -> Result<ProcessIdentity, String> {
    serde_json::from_value(
        property(value, key)
            .cloned()
            .ok_or("Committed Application process ownership proof is unavailable.")?,
    )
    .map_err(|_| "Invalid Application process ownership proof.".into())
}
fn owned_controller(
    path: &Path,
    launcher: &ProcessIdentity,
    ui: &ProcessIdentity,
    expected: &ConfiguredEndpoint,
) -> Result<OwnedController, String> {
    let value = discovery_value(path)?;
    let controller = decoded_identity(&value, "Controller")?;
    let launch_owner = decoded_identity(&value, "LaunchOwner")?;
    let external_ui = decoded_identity(&value, "ExternalUi")?;
    if controller.process_id == launch_owner.process_id
        || controller.process_id == external_ui.process_id
        || launch_owner.process_id == external_ui.process_id
        || !launch_owner.matches(launcher)
        || !external_ui.matches(ui)
        || !launcher.live()
        || !ui.live()
        || !controller.live()
        || !same_path(&controller.executable_path, &expected.dotnet)
    {
        return Err("Application controller/launcher/UI process ownership differs.".into());
    }
    let token_path = property(&value, "ControlTokenPath")
        .and_then(|value| value.as_str())
        .ok_or("Application capability path missing.")?;
    if !same_path(token_path, &expected.token_path) {
        return Err("Application capability path differs from frozen configuration.".into());
    }
    let client = client_from_value(&value)?;
    if client.address.port() != expected.port {
        return Err("Application endpoint differs from frozen configuration.".into());
    }
    let owner = property(&value, "StackOwnerToken")
        .and_then(|value| value.as_str())
        .ok_or("Application stack owner is unavailable.")?;
    Ok(OwnedController {
        client: client.for_stack_owner(owner)?,
        controller,
        launch_owner,
    })
}

/// Connectivity/ownership is separate from bootstrap and Start admission.
fn connected_status(status: &serde_json::Value) -> bool {
    status["mode"] == "Backtesting"
}
