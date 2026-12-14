//! Exact Windows process identities used only for owned Application lifecycle proof.
use serde::{Deserialize, Serialize};
use std::{path::Path, process::Child};
#[derive(Clone, Debug, PartialEq, Eq, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ProcessIdentity {
    #[serde(alias = "ProcessId")]
    pub process_id: u32,
    #[serde(alias = "StartedUtcTicks")]
    pub started_utc_ticks: i64,
    #[serde(alias = "ExecutablePath")]
    pub executable_path: String,
}
impl ProcessIdentity {
    pub fn matches(&self, other: &Self) -> bool {
        self.process_id == other.process_id
            && self.started_utc_ticks == other.started_utc_ticks
            && same_path(&self.executable_path, &other.executable_path)
    }
    pub fn current() -> Result<Self, String> {
        platform::current()
    }
    pub fn child(child: &Child) -> Result<Self, String> {
        platform::child(child)
    }
    pub fn live(&self) -> bool {
        platform::inspect(self.process_id).is_ok_and(|current| self.matches(&current))
    }
}
pub fn same_path(left: &str, right: &str) -> bool {
    fn normalize(path: &str) -> String {
        path.replace('\\', "/")
            .trim_start_matches("//?/")
            .to_lowercase()
    }
    Path::new(left).is_absolute()
        && Path::new(right).is_absolute()
        && normalize(left) == normalize(right)
}
#[cfg(windows)]
mod platform {
    use super::*;
    use std::{ffi::c_void, os::windows::io::AsRawHandle};
    #[repr(C)]
    #[derive(Default)]
    struct FileTime {
        low: u32,
        high: u32,
    }
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetProcessTimes(
            process: *mut c_void,
            creation: *mut FileTime,
            exit: *mut FileTime,
            kernel: *mut FileTime,
            user: *mut FileTime,
        ) -> i32;
        fn QueryFullProcessImageNameW(
            process: *mut c_void,
            flags: u32,
            path: *mut u16,
            size: *mut u32,
        ) -> i32;
        fn GetCurrentProcess() -> *mut c_void;
        fn OpenProcess(access: u32, inherit: i32, id: u32) -> *mut c_void;
        fn CloseHandle(handle: *mut c_void) -> i32;
        fn WaitForSingleObject(handle: *mut c_void, milliseconds: u32) -> u32;
    }
    fn capture(handle: *mut c_void, pid: u32) -> Result<ProcessIdentity, String> {
        let (mut creation, mut exit, mut kernel, mut user) = (
            FileTime::default(),
            FileTime::default(),
            FileTime::default(),
            FileTime::default(),
        );
        if unsafe { GetProcessTimes(handle, &mut creation, &mut exit, &mut kernel, &mut user) } == 0
        {
            return Err("Cannot verify process creation time.".into());
        }
        let ticks = (((creation.high as u64) << 32) | creation.low as u64)
            .checked_add(504_911_232_000_000_000)
            .and_then(|ticks| i64::try_from(ticks).ok())
            .ok_or("Invalid process creation time.")?;
        let mut path = vec![0u16; 32768];
        let mut length = path.len() as u32;
        if unsafe { QueryFullProcessImageNameW(handle, 0, path.as_mut_ptr(), &mut length) } == 0 {
            return Err("Cannot verify process executable path.".into());
        }
        let executable_path = String::from_utf16(&path[..length as usize])
            .map_err(|_| "Invalid process executable path.")?;
        Ok(ProcessIdentity {
            process_id: pid,
            started_utc_ticks: ticks,
            executable_path,
        })
    }
    pub fn current() -> Result<ProcessIdentity, String> {
        capture(unsafe { GetCurrentProcess() }, std::process::id())
    }
    pub fn child(child: &Child) -> Result<ProcessIdentity, String> {
        capture(child.as_raw_handle(), child.id())
    }
    pub fn inspect(pid: u32) -> Result<ProcessIdentity, String> {
        let handle = unsafe { OpenProcess(0x0010_0000 | 0x1000, 0, pid) };
        if handle.is_null() {
            return Err("Cannot verify controller process identity.".into());
        }
        let result = if unsafe { WaitForSingleObject(handle, 0) } == 0x102 {
            capture(handle, pid)
        } else {
            Err("Process identity is not currently live.".into())
        };
        unsafe { CloseHandle(handle) };
        result
    }
}
#[cfg(not(windows))]
mod platform {
    use super::*;
    pub fn current() -> Result<ProcessIdentity, String> {
        Err("Owned Application process verification requires Windows.".into())
    }
    pub fn child(_: &Child) -> Result<ProcessIdentity, String> {
        current()
    }
    pub fn inspect(_: u32) -> Result<ProcessIdentity, String> {
        current()
    }
}

#[cfg(all(test, windows))]
mod tests {
    use super::*;
    #[test]
    fn actual_current_process_identity_requires_exact_start_and_path() {
        let current = ProcessIdentity::current().unwrap();
        assert_eq!(current.process_id, std::process::id());
        assert!(current.started_utc_ticks > 504_911_232_000_000_000);
        assert!(current.live());
        let mut changed = current.clone();
        changed.started_utc_ticks += 1;
        assert!(!changed.live());
        let mut changed = current.clone();
        changed.executable_path.push_str(".different");
        assert!(!changed.live());
        assert!(current.matches(&current));
    }
    #[test]
    fn exited_child_is_not_live_while_its_os_handle_is_retained() {
        use std::process::{Command, Stdio};
        let mut child = Command::new(std::env::current_exe().unwrap())
            .args([
                "--exact",
                "backtesting::application_launcher::tests::owned_child_wait_fixture",
            ])
            .env("IFM_TEST_APPLICATION_JOIN_CHILD", "1")
            .stdout(Stdio::null())
            .stderr(Stdio::null())
            .spawn()
            .unwrap();
        let identity = ProcessIdentity::child(&child).unwrap();
        assert!(identity.live());
        child.wait().unwrap();
        assert!(!identity.live());
        // The Child value (and its process handle) intentionally remain in scope.
        assert_eq!(child.id(), identity.process_id);
    }
}
