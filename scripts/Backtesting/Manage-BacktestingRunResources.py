"""Owned generation resources on the dedicated services, authorized by a committed Quiesced control receipt.

This technical adapter never selects strategies or launches workers. Principal
provisioning uses the dedicated bootstrap administrator; data creation/removal
uses the restricted reset owners. No Development target is accepted.
"""
from __future__ import annotations
import argparse
from contextlib import contextmanager
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import uuid
from urllib.request import urlopen

HERE = Path(__file__).resolve().parent


def module(name, file):
    spec = importlib.util.spec_from_file_location(name, HERE / file)
    value = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(value)
    return value


infra_module = module("run_infrastructure", "Initialize-BacktestingInfrastructure.py")
verification = module("run_transport", "Verify-BacktestingInfrastructure.py")
WORK_ROOT = Path("E:/IFM/Backtesting").resolve()


def targets(instance: str, run_id: str, generation: int) -> dict:
    if not re.fullmatch(r"[a-f0-9]{32}", instance) or type(generation) is not int or not 0 < generation <= 2**63 - 1:
        raise ValueError("Invalid run infrastructure identity")
    run = uuid.UUID(run_id)
    if run.int == 0:
        raise ValueError("Run identity is required")
    key = hashlib.sha256(f"{instance}:{run.hex}:{generation}".encode()).hexdigest()[:32]
    return {"Key": key, "RunId": str(run), "Generation": generation,
            "PostgresDatabase": "ifm_backtest_" + key, "ScyllaKeyspace": "ifm_ticks_bt_" + key,
            "RuntimePrincipal": "ifm_bt_rt_" + key, "NatsAccount": "BACKTEST_RUN_" + key,
            "MutableDirectory": str(WORK_ROOT / "runs" / key)}


def validate_manifest(document: dict, instance: str) -> dict:
    if document.get("Version") != 1 or not isinstance(document.get("Targets"), dict):
        raise ValueError("Unsupported target registry")
    supplied = document["Targets"]
    if supplied.get("InfrastructureInstance") != instance:
        raise ValueError("Target registry belongs to another infrastructure instance")
    identity = supplied.get("Identity", {})
    expected = targets(instance, identity.get("RunId", ""), identity.get("Generation"))
    for key in ["PostgresDatabase", "ScyllaKeyspace", "RuntimePrincipal", "NatsAccount"]:
        if supplied.get(key) != expected[key]:
            raise ValueError("Target registry contains an unowned " + key)
    if not Path(supplied.get("MutableDirectory", "")).is_absolute() or Path(supplied["MutableDirectory"]).resolve() != Path(expected["MutableDirectory"]).resolve():
        raise ValueError("Mutable files must remain in this exact owned Backtesting generation")
    if set(document.get("Containers", {})) != set(infra_module.NAMES):
        raise ValueError("Explicit dedicated container identities are required")
    previous = document.get("PreviousRun")
    if previous is not None:
        if not isinstance(previous, dict) or set(previous) != {"RunId", "Generation", "TargetSha256"}:
            raise ValueError("A previous run requires its exact immutable target identity")
        old = targets(instance, previous["RunId"], previous["Generation"])
        if old["RunId"] == expected["RunId"] or not re.fullmatch(r"[a-f0-9]{64}", previous.get("TargetSha256", "")):
            raise ValueError("A run cannot retire itself or an unqualified previous target")
    return expected


@contextmanager
def exclusive(path: Path):
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("a+b") as lock:
        if lock.tell() == 0:
            lock.write(b"0"); lock.flush()
        lock.seek(0)
        if os.name == "nt":
            import msvcrt
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        else:
            import fcntl
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        try:
            yield
        finally:
            lock.seek(0)
            if os.name == "nt":
                msvcrt.locking(lock.fileno(), msvcrt.LK_UNLCK, 1)
            else:
                fcntl.flock(lock, fcntl.LOCK_UN)


def write_json(path: Path, value):
    temporary = path.with_suffix(path.suffix + ".new")
    temporary.write_text(json.dumps(value, indent=2), encoding="utf-8")
    os.replace(temporary, path)


def read_bounded(path: Path, limit: int = 65536) -> bytes:
    with path.open("rb") as source:
        raw = source.read(limit + 1)
    if len(raw) > limit:
        raise ValueError("Operational evidence exceeds its bounded size")
    return raw


def process_is_proven_absent(pid: int) -> bool:
    if os.name == "nt":
        import ctypes
        from ctypes import wintypes
        kernel = ctypes.WinDLL("kernel32", use_last_error=True)
        kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
        kernel.OpenProcess.restype = wintypes.HANDLE
        kernel.CloseHandle.argtypes = [wintypes.HANDLE]
        kernel.GetExitCodeProcess.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
        handle = kernel.OpenProcess(0x1000, False, pid)  # Query limited information only.
        if not handle:
            return ctypes.get_last_error() == 87  # Invalid parameter: PID absent. Access denied is not absence.
        try:
            code = wintypes.DWORD()
            return bool(kernel.GetExitCodeProcess(handle, ctypes.byref(code))) and code.value != 259
        finally:
            kernel.CloseHandle(handle)
    try:
        os.kill(pid, 0)
        return False
    except ProcessLookupError:
        return True
    except PermissionError:
        return False


def query_process_identity(pid: int) -> dict:
    """Read one pinned Windows process handle; never terminate or alter it.

    UTC ticks use the same 100ns epoch as .NET Process.StartTime.ToUniversalTime().Ticks.
    Query failures are uncertainty, never process absence.
    """
    if os.name != "nt":
        return {"Status": "absent" if process_is_proven_absent(pid) else "unknown"}
    import ctypes
    from ctypes import wintypes
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    kernel.CloseHandle.restype = wintypes.BOOL
    kernel.GetExitCodeProcess.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
    kernel.GetExitCodeProcess.restype = wintypes.BOOL
    kernel.GetProcessTimes.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.FILETIME), ctypes.POINTER(wintypes.FILETIME),
                                      ctypes.POINTER(wintypes.FILETIME), ctypes.POINTER(wintypes.FILETIME)]
    kernel.GetProcessTimes.restype = wintypes.BOOL
    kernel.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)]
    kernel.QueryFullProcessImageNameW.restype = wintypes.BOOL
    handle = kernel.OpenProcess(0x1000, False, pid)
    if not handle:
        error = ctypes.get_last_error()
        return {"Status": "absent" if error == 87 else "unknown", "Win32Error": error}
    try:
        code = wintypes.DWORD()
        if not kernel.GetExitCodeProcess(handle, ctypes.byref(code)):
            return {"Status": "unknown", "Win32Error": ctypes.get_last_error()}
        if code.value != 259:
            return {"Status": "exited", "ExitCode": code.value}
        created, exited, kernel_time, user_time = (wintypes.FILETIME() for _ in range(4))
        if not kernel.GetProcessTimes(handle, ctypes.byref(created), ctypes.byref(exited), ctypes.byref(kernel_time), ctypes.byref(user_time)):
            return {"Status": "unknown", "Win32Error": ctypes.get_last_error()}
        ticks = ((created.dwHighDateTime << 32) | created.dwLowDateTime) + 504911232000000000
        result = {"Status": "running", "StartedUtcTicks": ticks}
        capacity = wintypes.DWORD(32768)
        image = ctypes.create_unicode_buffer(capacity.value)
        if kernel.QueryFullProcessImageNameW(handle, 0, image, ctypes.byref(capacity)):
            result["ExecutablePath"] = image.value
        else:
            result["ImageWin32Error"] = ctypes.get_last_error()
        return result
    finally:
        kernel.CloseHandle(handle)


def process_identity_is_proven_absent(expected: dict) -> bool:
    """Prove absence of the recorded identity, allowing a different process to reuse its PID.

    Matching creation time stays live/unverified even when the image is missing or
    different. Only a proven different creation time establishes PID reuse.
    """
    observed = query_process_identity(expected["ProcessId"])
    if observed.get("Status") in ("absent", "exited"):
        return True
    ticks = observed.get("StartedUtcTicks")
    return observed.get("Status") == "running" and type(ticks) is int and ticks > 0 and ticks != expected["StartedUtcTicks"]


def validate_quiescence(raw: bytes, expected_hash: str, target: dict, target_hash: str):
    if len(raw) > 65536 or hashlib.sha256(raw).hexdigest() != expected_hash:
        raise ValueError("Quiescence evidence differs from the committed control receipt")
    proof = json.loads(raw)
    if not isinstance(proof, dict) or proof.get("RunId") != target["RunId"] or proof.get("Generation") != target["Generation"] or proof.get("TargetSha256") != target_hash:
        raise ValueError("Quiescence evidence belongs to another target/generation")
    workers = proof.get("TradingWorkers")
    if proof.get("Scope") not in ["ResourceQualificationOnly", "BacktestingWorkers"] or not isinstance(workers, list) or len(workers) > 32:
        raise ValueError("Explicit bounded worker ownership evidence is required")
    if proof["Scope"] == "ResourceQualificationOnly" and workers:
        raise ValueError("Resource-only qualification must not claim trading workers")
    for worker in workers:
        if not isinstance(worker, dict):
            raise ValueError("Worker ownership identity is invalid")
        pid = worker.get("ProcessId")
        if type(pid) is not int or not 0 < pid <= 2**31-1 or type(worker.get("StartedUtcTicks")) is not int or worker["StartedUtcTicks"] <= 0 or not Path(worker.get("ExecutablePath", "")).is_absolute():
            raise ValueError("Worker ownership identity is invalid")
        if not process_identity_is_proven_absent(worker):
            raise ValueError("A recorded worker identity is live/unverified; reset requires proven original process exit")


def validate_directory(directory: Path, expected_owner: str, allow_absent: bool = True):
    """Check ancestors before enumeration, then reject every link before descending."""
    for ancestor in reversed([directory, *directory.parents]):
        if ancestor.is_symlink() or ancestor.exists() and getattr(ancestor.lstat(), "st_file_attributes", 0) & 0x400:
            raise ValueError("Generation paths refuse reparse points")
    if not directory.exists():
        if allow_absent:
            return
        raise ValueError("Owned generation directory is absent")
    marker = directory / ".ifm-backtesting-owner.json"
    if not marker.is_file() or marker.read_text(encoding="utf-8") != expected_owner:
        raise ValueError("Refusing an unowned mutable directory")
    pending = [directory]
    while pending:
        current = pending.pop()
        with os.scandir(current) as entries:
            for entry in entries:
                attributes = getattr(entry.stat(follow_symlinks=False), "st_file_attributes", 0)
                if entry.is_symlink() or attributes & 0x400:
                    raise ValueError("Generation file cleanup refuses every reparse point")
                if entry.is_dir(follow_symlinks=False):
                    pending.append(Path(entry.path))


class RunResources:
    def __init__(self, infrastructure, manifest_path: Path):
        self.infrastructure = infrastructure
        raw = read_bounded(manifest_path)
        self.document = json.loads(raw)
        self.target = validate_manifest(self.document, infrastructure.credentials["instance"])
        self.digest = hashlib.sha256(raw).hexdigest()
        self.quiescence_path = manifest_path.with_suffix(".quiescence.json")
        self.metadata_path = infrastructure.state / "generations" / (self.target["Key"] + ".json")
        self.marker = json.dumps({"Instance": infrastructure.credentials["instance"], "RunId": self.target["RunId"],
                                  "Generation": self.target["Generation"], "TargetSha256": self.digest}, separators=(",", ":"))

    def validate_authority(self):
        owner = self.infrastructure
        for name, expected in self.document["Containers"].items():
            row = owner.inspect(name)
            if not row or row["Id"] != expected or not row["State"]["Running"] or row["Config"]["Labels"].get(infra_module.OWNER) != owner.credentials["instance"]:
                raise ValueError("Dedicated container ownership changed; no generation resources were changed")
        # Only UUID/positive integer/hex values derived above enter this read-only control query.
        row = owner.postgres("ifm_backtest_control", "pg-control", "ifm_backtest_control",
            f"SELECT json_build_object('stage',r.stage,'generation',r.generation,'target',r.target_hash,'evidence',r.evidence_hash) FROM backtesting_control.run r JOIN backtesting_control.current_run p ON p.run_id=r.run_id AND p.slot=1 WHERE r.run_id='{self.target['RunId']}'::uuid;").stdout.strip()
        receipt = json.loads(row) if row else None
        if not receipt or {key: receipt.get(key) for key in ["stage", "generation", "target"]} != {"stage": "Quiesced", "generation": self.target["Generation"], "target": self.digest}:
            raise ValueError("A committed matching Quiesced control receipt is required; no reset/provisioning was performed")
        validate_quiescence(read_bounded(self.quiescence_path), receipt.get("evidence", ""), self.target, self.digest)

    def validate_retirement_authority(self, successor):
        # The old receipt remains terminal and readable until a deliberate new
        # Start commits this exact target and then proves worker quiescence.
        # A historical Quiesced receipt alone is never permission to reset a
        # superseded generation after the current pointer has moved.
        if successor.infrastructure is not self.infrastructure:
            raise ValueError("Retirement requires the same verified infrastructure owner")
        successor.validate_authority()
        expected = {"RunId": self.target["RunId"], "Generation": self.target["Generation"], "TargetSha256": self.digest}
        if successor.document.get("PreviousRun") != expected:
            raise ValueError("The accepted successor does not own retirement of this previous run")
        proof = json.loads(read_bounded(successor.quiescence_path))
        if proof.get("RetiringRuns") != [expected]:
            raise ValueError("Committed quiescence must explicitly cover the retiring run")
        if self.document["Containers"] != successor.document["Containers"]:
            raise ValueError("Retirement container identities changed")
        row = self.infrastructure.postgres("ifm_backtest_control", "pg-control", "ifm_backtest_control",
            f"SELECT json_build_object('stage',stage,'generation',generation,'target',target_hash) FROM backtesting_control.run WHERE run_id='{self.target['RunId']}'::uuid;").stdout.strip()
        receipt = json.loads(row) if row else None
        if not receipt or receipt.get("stage") not in ["Stopped", "Completed", "Failed"] or receipt.get("generation") != self.target["Generation"] or receipt.get("target") != self.digest:
            raise ValueError("Only the matching terminal previous run may be retired by a successor")

    def metadata(self):
        if not self.metadata_path.exists():
            return None
        value = json.loads(self.metadata_path.read_text(encoding="utf-8"))
        if value.get("Owner") != self.marker:
            raise ValueError("Generation metadata ownership differs")
        for key, secret in value.get("Secrets", {}).items():
            if not re.fullmatch(r"[a-f0-9]{64}", secret):
                raise ValueError("Invalid generation secret format")
            self.infrastructure.credentials["generation-" + key] = secret  # Redact failures as well as ordinary bootstrap secrets.
        return value

    def database(self):
        name = self.target["PostgresDatabase"]
        raw = self.infrastructure.postgres("ifm_backtest_reset", "pg-reset", "postgres",
            f"SELECT json_build_object('owner',pg_get_userbyid(datdba),'marker',shobj_description(oid,'pg_database')) FROM pg_database WHERE datname='{name}';").stdout.strip()
        if not raw:
            return False
        actual = json.loads(raw)
        if actual != {"owner": "ifm_backtest_reset", "marker": self.marker}:
            raise ValueError("Refusing an unowned existing PostgreSQL database")
        return True

    def keyspace(self):
        name = self.target["ScyllaKeyspace"]
        raw = self.infrastructure.cql("scylla-reset", f"SELECT keyspace_name FROM system_schema.keyspaces WHERE keyspace_name='{name}';").stdout
        if name not in raw:
            return False
        # cqlsh's SELECT JSON display double-escapes embedded JSON quotes. Read
        # the plain text column and compare its exact canonical ownership value.
        raw = self.infrastructure.cql("scylla-reset", f"SELECT owner FROM {name}.backtesting_owner WHERE id=1;").stdout
        values = [line.strip() for line in raw.splitlines() if line.strip().startswith('{')]
        if values != [self.marker]:
            raise ValueError("Refusing an unowned existing Scylla keyspace")
        return True

    def configuration(self):
        path = self.infrastructure.state / "nats.conf"
        value = json.loads(path.read_text(encoding="utf-8"))
        if value.get("server_name") != "ifm-backtest-nats" or "BACKTEST_CONTROL" not in value.get("accounts", {}):
            raise ValueError("Refusing an unexpected NATS server configuration")
        return path, value

    def generation_account(self, passwords):
        return {"jetstream": "enabled", "users": [
            {"user": "ifm_bt_reset_" + self.target["Key"], "password": passwords["nats-reset"]},
            {"user": self.target["RuntimePrincipal"], "password": passwords["nats"], "permissions": {
                "publish": {"allow": [">"], "deny": ["$JS.API.STREAM.DELETE.>", "$JS.API.STREAM.PURGE.>"]},
                "subscribe": {"allow": [">"]}}}]}

    def validate_account(self, config, metadata):
        existing = config["accounts"].get(self.target["NatsAccount"])
        if existing is not None and existing != self.generation_account(metadata["Secrets"]):
            raise ValueError("Refusing an unowned NATS account")

    def cql_role_exists(self):
        # Scylla's auth storage table names are not a public CQL contract.
        rows = self.infrastructure.cql("scylla-admin", "LIST ROLES;").stdout
        return any(line.split("|", 1)[0].strip() == self.target["RuntimePrincipal"] for line in rows.splitlines())

    def reload_nats(self, path, value):
        previous = path.read_bytes()
        write_json(path, value)
        try:
            self.infrastructure.run("docker", "exec", infra_module.NAMES[2], "nats-server", "-t", "-c", "/run/ifm-secrets/nats.conf")
            self.infrastructure.run("docker", "kill", "--signal", "HUP", infra_module.NAMES[2])
        except Exception:
            path.write_bytes(previous)
            raise

    def prove_all_resources_absent(self):
        """Read-only proof for a terminal generation that never wrote metadata.

        No ownership is inferred from a generated name. Any present resource,
        malformed/failed query or reparse point refuses retirement entirely.
        """
        owner, t = self.infrastructure, self.target
        raw = owner.postgres("ifm_backtest_admin", "pg-admin", "postgres",
            f"SELECT json_build_object('database',EXISTS(SELECT 1 FROM pg_database WHERE datname='{t['PostgresDatabase']}'),"
            f"'runtime_role',EXISTS(SELECT 1 FROM pg_roles WHERE rolname='{t['RuntimePrincipal']}'));").stdout.strip()
        pg = json.loads(raw)
        if not isinstance(pg, dict) or set(pg) != {"database", "runtime_role"} or any(type(value) is not bool for value in pg.values()):
            raise ValueError("PostgreSQL absence evidence is unqualified")
        if any(pg.values()):
            raise ValueError("Missing generation metadata cannot retire a present PostgreSQL resource or runtime principal")
        raw = owner.cql("scylla-reset", f"SELECT keyspace_name FROM system_schema.keyspaces WHERE keyspace_name='{t['ScyllaKeyspace']}';").stdout
        if (t["ScyllaKeyspace"] in [line.strip() for line in raw.splitlines()] or not re.search(r"\(0 rows?\)\s*$", raw)
                or "keyspace_name" not in [line.strip() for line in raw.splitlines()]):
            raise ValueError("Missing generation metadata requires proven absent Scylla keyspace")
        raw = owner.cql("scylla-admin", "LIST ROLES;").stdout
        lines = [line.strip() for line in raw.splitlines()]
        headers = [line for line in lines if line.split("|", 1)[0].strip() == "role"]
        counts = re.findall(r"^\((\d+) rows?\)$", raw, re.MULTILINE)
        if len(headers) != 1 or len(counts) != 1:
            raise ValueError("Scylla runtime-principal absence evidence is unqualified")
        width = len(headers[0].split("|"))
        rows = [line.split("|")[0].strip() for line in lines if "|" in line and len(line.split("|")) == width and line != headers[0]]
        if len(rows) != int(counts[0]) or len(set(rows)) != len(rows) or not {"ifm_backtest_admin", "ifm_backtest_reset"}.issubset(rows):
            raise ValueError("Scylla runtime-principal absence evidence is unqualified")
        if t["RuntimePrincipal"] in rows:
            raise ValueError("Missing generation metadata cannot retire a present Scylla runtime principal")
        _, config = self.configuration()
        if t["NatsAccount"] in config["accounts"]:
            raise ValueError("Missing generation metadata cannot retire a present NATS account")
        # Disk configuration alone cannot prove the running server has reloaded.
        # Bind the loopback observation to the already-owned exact container.
        nats = owner.inspect(infra_module.NAMES[2])
        if (not nats or nats.get("Id") != self.document["Containers"][infra_module.NAMES[2]]
                or nats.get("NetworkSettings", {}).get("Ports", {}).get("8222/tcp") != [{"HostIp": "127.0.0.1", "HostPort": "18222"}]):
            raise ValueError("NATS absence observation is not bound to the owned monitor endpoint")
        with urlopen("http://127.0.0.1:18222/accountz", timeout=5) as response:
            raw = response.read(65537)
        if len(raw) > 65536:
            raise ValueError("NATS account absence evidence exceeds its bound")
        live = json.loads(raw)
        accounts = live.get("accounts") if isinstance(live, dict) else None
        if (not isinstance(live.get("server_id") if isinstance(live, dict) else None, str)
                or not isinstance(accounts, list) or len(accounts) > 1024 or any(not isinstance(account, str) or len(account) > 256 for account in accounts)
                or "BACKTEST_CONTROL" not in accounts or len(set(accounts)) != len(accounts)):
            raise ValueError("Running NATS account absence evidence is unqualified")
        if t["NatsAccount"] in accounts:
            raise ValueError("Missing generation metadata cannot retire a NATS account still loaded by the server")
        directory = Path(t["MutableDirectory"])
        validate_directory(directory, self.marker)
        if directory.exists():
            raise ValueError("Missing generation metadata cannot retire a present mutable directory")
        return {"PostgresDatabaseAbsent": True, "PostgresRuntimeRoleAbsent": True, "ScyllaKeyspaceAbsent": True,
                "ScyllaRuntimeRoleAbsent": True, "NatsConfiguredAccountAbsent": True, "NatsRunningAccountAbsent": True, "MutableDirectoryAbsent": True}

    def prepare(self):
        self.validate_authority()
        owner, t = self.infrastructure, self.target
        self.metadata_path.parent.mkdir(parents=True, exist_ok=True)
        value = self.metadata()
        directory = Path(t["MutableDirectory"])
        validate_directory(directory, self.marker)
        path, config = self.configuration()
        if value is None or value.get("State") == "Retired":
            existing_pg_role = owner.postgres("ifm_backtest_admin", "pg-admin", "postgres",
                f"SELECT json_build_object('marker',shobj_description(oid,'pg_authid')) FROM pg_roles WHERE rolname='{t['RuntimePrincipal']}';").stdout.strip()
            existing_cql_role = self.cql_role_exists()
            # A retired generation may keep its disabled principals, but no data/account/files.
            if value is None and (existing_pg_role or existing_cql_role):
                raise ValueError("Refusing an unowned pre-existing runtime principal")
            if self.database() or self.keyspace() or t["NatsAccount"] in config["accounts"] or directory.exists():
                raise ValueError("Fresh generation creation requires absent owned data resources; retire them explicitly first")
        if value is None or value.get("State") == "Retired":
            value = {"Owner": self.marker, "State": "Preparing", "Secrets": {key: secrets.token_hex(32) for key in ["pg", "scylla", "nats", "nats-reset"]}}
            write_json(self.metadata_path, value)
        self.metadata()  # Register every new secret with the redactor before any external call.
        passwords = value["Secrets"]
        self.validate_account(config, value)
        role = t["RuntimePrincipal"]
        existing = owner.postgres("ifm_backtest_admin", "pg-admin", "postgres",
            f"SELECT json_build_object('marker',shobj_description(oid,'pg_authid')) FROM pg_roles WHERE rolname='{role}';").stdout.strip()
        if existing and json.loads(existing) != {"marker": self.marker}:
            raise ValueError("Refusing an unowned runtime principal")
        # Dedicated bootstrap administration provisions principals only; reset data operations below use restricted owners.
        owner.postgres("ifm_backtest_admin", "pg-admin", "postgres", f"""
            BEGIN;
            DO $$ BEGIN IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='{role}') THEN CREATE ROLE {role}; END IF; END $$;
            ALTER ROLE {role} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION PASSWORD '{passwords['pg']}';
            COMMENT ON ROLE {role} IS '{self.marker}';
            COMMIT;
        """)
        if not self.database():
            owner.postgres("ifm_backtest_reset", "pg-reset", "postgres", f"CREATE DATABASE {t['PostgresDatabase']} OWNER ifm_backtest_reset; COMMENT ON DATABASE {t['PostgresDatabase']} IS '{self.marker}';")
        owner.postgres("ifm_backtest_reset", "pg-reset", "postgres", f"REVOKE ALL ON DATABASE {t['PostgresDatabase']} FROM PUBLIC; GRANT CONNECT,CREATE,TEMPORARY ON DATABASE {t['PostgresDatabase']} TO {role};")
        # Database CREATE permits application-owned namespaces, but PostgreSQL
        # 15+ deliberately does not confer CREATE on its existing public schema.
        # The normal event/sequence contexts also create objects there. Scope
        # these grants to this verified fresh database, never postgres/control.
        owner.postgres("ifm_backtest_reset", "pg-reset", t["PostgresDatabase"],
            f"REVOKE ALL ON SCHEMA public FROM PUBLIC; GRANT USAGE,CREATE ON SCHEMA public TO {role};")
        owner.cql("scylla-admin", f"CREATE ROLE IF NOT EXISTS {role} WITH PASSWORD='{passwords['scylla']}' AND LOGIN=true AND SUPERUSER=false; ALTER ROLE {role} WITH PASSWORD='{passwords['scylla']}' AND LOGIN=true;")
        if not self.keyspace():
            owner.cql("scylla-reset", f"""
                CREATE KEYSPACE {t['ScyllaKeyspace']} WITH replication={{'class':'SimpleStrategy','replication_factor':1}};
                CREATE TABLE {t['ScyllaKeyspace']}.backtesting_owner(id int PRIMARY KEY,owner text);
                INSERT INTO {t['ScyllaKeyspace']}.backtesting_owner(id,owner) VALUES(1,'{self.marker}');
            """)
        for permission in ["SELECT", "MODIFY", "CREATE", "ALTER"]:
            owner.cql("scylla-reset", f"GRANT {permission} ON KEYSPACE {t['ScyllaKeyspace']} TO {role};")
        config["accounts"][t["NatsAccount"]] = self.generation_account(passwords)
        self.reload_nats(path, config)
        marker_file = directory / ".ifm-backtesting-owner.json"
        if directory.exists() and (not marker_file.is_file() or marker_file.read_text(encoding="utf-8") != self.marker):
            raise ValueError("Refusing an unowned mutable directory")
        directory.mkdir(parents=True, exist_ok=True)
        marker_file.write_text(self.marker, encoding="utf-8")
        value["State"] = "Prepared"
        write_json(self.metadata_path, value)
        return {"Status": "Prepared", "RunId": t["RunId"], "Generation": t["Generation"], "TargetSha256": self.digest}

    def retire(self, successor=None):
        if successor is None:
            self.validate_authority()
        else:
            self.validate_retirement_authority(successor)
        owner, t = self.infrastructure, self.target
        value = self.metadata()
        if value is None:
            if successor is None:
                raise ValueError("No owned generation metadata exists; absence-only retirement requires a terminal predecessor and committed quiesced successor")
            absence = self.prove_all_resources_absent()
            proof = {"Kind": "AlreadyAbsent", "PreviousTargetSha256": self.digest, "Absence": absence,
                     "Successor": {"RunId": successor.target["RunId"], "Generation": successor.target["Generation"], "TargetSha256": successor.digest,
                                   "QuiescenceSha256": hashlib.sha256(read_bounded(successor.quiescence_path)).hexdigest()}}
            proof_hash = hashlib.sha256(json.dumps(proof, separators=(",", ":"), sort_keys=True).encode()).hexdigest()
            self.metadata_path.parent.mkdir(parents=True, exist_ok=True)
            write_json(self.metadata_path, {"Owner": self.marker, "State": "Retired", "Retirement": proof, "RetirementEvidenceSha256": proof_hash})
            return {"Status": "Retired", "RunId": t["RunId"], "Generation": t["Generation"], "TargetSha256": self.digest,
                    "AlreadyAbsent": True, "AbsenceEvidenceSha256": proof_hash}
        if value.get("State") == "Retired" and value.get("Retirement", {}).get("Kind") == "AlreadyAbsent":
            self.prove_all_resources_absent()
            proof_hash = hashlib.sha256(json.dumps(value["Retirement"], separators=(",", ":"), sort_keys=True).encode()).hexdigest()
            if proof_hash != value.get("RetirementEvidenceSha256"):
                raise ValueError("Retained absence-only retirement evidence changed")
            return {"Status": "Retired", "RunId": t["RunId"], "Generation": t["Generation"], "TargetSha256": self.digest,
                    "AlreadyAbsent": True, "AlreadyRetired": True, "AbsenceEvidenceSha256": proof_hash}
        database_exists = self.database()
        keyspace_exists = self.keyspace()
        directory = Path(t["MutableDirectory"])
        validate_directory(directory, self.marker)
        path, config = self.configuration()
        if value["State"] == "Retired":
            if database_exists or keyspace_exists or directory.exists() or t["NatsAccount"] in config["accounts"]:
                raise ValueError("Retired generation unexpectedly has resources again")
            return {"Status": "Retired", "RunId": t["RunId"], "Generation": t["Generation"],
                    "TargetSha256": self.digest, "AlreadyRetired": True}
        self.validate_account(config, value)
        role = t["RuntimePrincipal"]
        # Stop accepting the old generation's logins before any data disappears.
        pg_role = owner.postgres("ifm_backtest_admin", "pg-admin", "postgres",
            f"SELECT json_build_object('marker',shobj_description(oid,'pg_authid')) FROM pg_roles WHERE rolname='{role}';").stdout.strip()
        if pg_role:
            if json.loads(pg_role) != {"marker": self.marker}:
                raise ValueError("Refusing an unowned runtime principal during retirement")
            owner.postgres("ifm_backtest_admin", "pg-admin", "postgres", f"ALTER ROLE {role} NOLOGIN;")
        if self.cql_role_exists():
            owner.cql("scylla-admin", f"ALTER ROLE {role} WITH LOGIN=false;")
        if database_exists:
            # No FORCE: an unquiesced PostgreSQL writer makes reset fail visibly.
            owner.postgres("ifm_backtest_reset", "pg-reset", "postgres", f"DROP DATABASE {t['PostgresDatabase']};")
        if keyspace_exists:
            owner.cql("scylla-reset", f"DROP KEYSPACE {t['ScyllaKeyspace']};")
        if t["NatsAccount"] in config["accounts"]:
            reset_user = "ifm_bt_reset_" + t["Key"]
            client = verification.Nats(reset_user, value["Secrets"]["nats-reset"])
            try:
                for _ in range(1000):
                    result = client.request("$JS.API.STREAM.LIST", {"offset": 0})
                    if result.get("error"):
                        raise ValueError("Could not enumerate owned generation streams")
                    streams = result.get("streams", [])
                    if not streams:
                        break
                    for stream in streams:
                        name = stream["config"]["name"]
                        if not client.request("$JS.API.STREAM.DELETE." + name, {}).get("success"):
                            raise ValueError("Owned stream cleanup failed")
                else:
                    raise ValueError("Owned stream cleanup exceeded its bounded work limit")
            finally:
                client.close()
            del config["accounts"][t["NatsAccount"]]
            self.reload_nats(path, config)
        if directory.exists():
            if directory.resolve() != (WORK_ROOT / "runs" / t["Key"]).resolve() or (directory / ".ifm-backtesting-owner.json").read_text(encoding="utf-8") != self.marker:
                raise ValueError("Refusing unowned generation file cleanup")
            validate_directory(directory, self.marker, allow_absent=False)
            shutil.rmtree(directory)
        value = {"Owner": self.marker, "State": "Retired"}
        write_json(self.metadata_path, value)
        return {"Status": "Retired", "RunId": t["RunId"], "Generation": t["Generation"], "TargetSha256": self.digest}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["prepare", "retire"])
    parser.add_argument("--state-directory", required=True, type=Path)
    parser.add_argument("--evidence-directory", required=True, type=Path)
    parser.add_argument("--manifest", required=True, type=Path)
    parser.add_argument("--successor-manifest", type=Path,
        help="Retire the terminal previous run using the current committed Quiesced successor")
    args = parser.parse_args()
    infrastructure = infra_module.Infrastructure(args.state_directory, args.evidence_directory)
    with exclusive(infrastructure.state / "generation-operation.lock"):
        resource = RunResources(infrastructure, args.manifest)
        if args.successor_manifest and args.action != "retire":
            raise ValueError("Successor authorization is restricted to previous-run retirement")
        successor = RunResources(infrastructure, args.successor_manifest) if args.successor_manifest else None
        result = resource.prepare() if args.action == "prepare" else resource.retire(successor)
        print(json.dumps(result))


if __name__ == "__main__":
    main()
