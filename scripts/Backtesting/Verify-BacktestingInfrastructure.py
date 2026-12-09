"""Actual permission/isolation probes against dedicated Backtesting containers only."""
from __future__ import annotations
import argparse
import importlib.util
import json
from pathlib import Path
import socket
import time
import uuid
from urllib.request import urlopen

spec = importlib.util.spec_from_file_location("infrastructure", Path(__file__).with_name("Initialize-BacktestingInfrastructure.py"))
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class Nats:
    def __init__(self, user=None, password=None):
        self.socket = socket.create_connection(("127.0.0.1", 14222), timeout=5)
        self.socket.settimeout(5)
        self.file = self.socket.makefile("rb")
        if not self.file.readline().startswith(b"INFO "):
            raise ValueError("Backtesting NATS did not identify its protocol")
        connect = {"verbose": False, "pedantic": True, "lang": "python", "version": "backtesting-isolation-probe"}
        if user:
            connect.update(user=user, **{"pass": password})
        self.socket.sendall(b"CONNECT " + json.dumps(connect).encode() + b"\r\nPING\r\n")
        while True:
            line = self.file.readline()
            if line.startswith(b"-ERR") or line.startswith(b"-Err"):
                self.close()
                raise PermissionError("Backtesting NATS rejected this identity")
            if line == b"PONG\r\n":
                break
            if not line:
                self.close()
                raise ConnectionError("Backtesting NATS closed authentication")

    def close(self):
        self.file.close()
        self.socket.close()

    def request(self, subject, payload):
        inbox = "_INBOX.backtest." + uuid.uuid4().hex
        data = json.dumps(payload).encode()
        self.socket.sendall(f"SUB {inbox} 1\r\nUNSUB 1 1\r\nPUB {subject} {inbox} {len(data)}\r\n".encode() + data + b"\r\n")
        for _ in range(100):
            line = self.file.readline()
            if line.startswith(b"MSG "):
                size = int(line.split()[-1])
                value = self.file.read(size)
                if self.file.read(2) != b"\r\n":
                    raise ValueError("Invalid NATS response framing")
                return json.loads(value)
            if line == b"PING\r\n":
                self.socket.sendall(b"PONG\r\n")
            elif line.lower().startswith(b"-err"):
                raise PermissionError("Backtesting NATS denied the request")
            elif not line:
                raise ConnectionError("Backtesting NATS closed the request")
        raise TimeoutError("Backtesting NATS response did not finish")

    def require_publish_denied(self, subject):
        self.socket.sendall(f"PUB {subject} 0\r\n\r\nPING\r\n".encode())
        for _ in range(20):
            line = self.file.readline()
            if line.lower().startswith(b"-err") and b"permissions" in line.lower():
                return
            if line == b"PONG\r\n" or not line:
                raise AssertionError("Runtime identity unexpectedly published a privileged request")
        raise TimeoutError("Permission denial was not observed")


def verify(instance):
    credentials = instance.credentials
    checks = []

    def record(name):
        checks.append({"Name": name, "Status": "Passed"})

    containers = {}
    for name, image in zip(module.NAMES, module.IMAGES):
        row = instance.inspect(name)
        assert row and row["Config"]["Labels"][module.OWNER] == credentials["instance"]
        assert row["State"]["Running"]
        assert set(row["NetworkSettings"]["Networks"]) == {"ifm-backtest-private"}
        expected_image = json.loads(instance.run("docker", "image", "inspect", image).stdout)[0]["Id"]
        assert row["Image"] == expected_image
        for bindings in row["NetworkSettings"]["Ports"].values():
            assert bindings and all(binding["HostIp"] == "127.0.0.1" for binding in bindings)
        containers[name] = row["Id"]
    record("DedicatedOwnedContainersCachedImagesPrivateNetworkAndLoopbackPorts")
    development = [instance.inspect(name) for name in ["ifm_db", "ifm-scylladb", "ifm-nats-server"]]
    dev_volumes = {m["Name"] for row in development if row for m in row["Mounts"] if m["Type"] == "volume"}
    own_volumes = {m["Name"] for name in module.NAMES for m in instance.inspect(name)["Mounts"] if m["Type"] == "volume"}
    assert not (dev_volumes & own_volumes)
    record("NoDevelopmentDataVolumesReused")

    allowed = instance.postgres("ifm_backtest_runtime", "pg-runtime", "ifm_backtest_permission_probe",
        "INSERT INTO public.backtest_permission_probe VALUES(1) ON CONFLICT(id) DO NOTHING; SELECT count(*) FROM public.backtest_permission_probe WHERE id=1;")
    assert allowed.stdout.strip() == "1"
    record("PostgresRuntimeReadsAndWritesOwnedProbe")
    for target in ["ifm_backtest_control", "ifm_development_denied_probe"]:
        denied = instance.postgres("ifm_backtest_runtime", "pg-runtime", target, "SELECT 1;", check=False)
        assert denied.returncode != 0 and "permission denied" in denied.stderr.lower()
    record("PostgresRuntimeCannotConnectToControlOrProtectedDatabase")
    denied = instance.postgres("ifm_backtest_runtime", "pg-runtime", "ifm_backtest_permission_probe",
        "CREATE ROLE backtest_runtime_must_not_create_roles;", check=False)
    assert denied.returncode != 0 and "permission denied" in denied.stderr.lower()
    record("PostgresRuntimeCannotAdministerRoles")
    denied = instance.postgres("ifm_backtest_reset", "pg-reset", "postgres", "DROP DATABASE ifm_backtest_control;", check=False)
    assert denied.returncode != 0 and "owner" in denied.stderr.lower()
    record("PostgresResetRoleCannotDropControlDatabase")
    anonymous = instance.run("docker", "exec", module.NAMES[0], "psql", "-XwAt", "-U", "ifm_backtest_runtime", "-d", "ifm_backtest_permission_probe", "-c", "SELECT 1;", check=False)
    assert anonymous.returncode != 0 and "password" in anonymous.stderr.lower()
    record("PostgresAnonymousAccessRejected")

    instance.cql("scylla-admin", "CREATE TABLE IF NOT EXISTS ifm_development_denied_probe.probe(id int PRIMARY KEY); INSERT INTO ifm_development_denied_probe.probe(id) VALUES(99);")
    allowed = instance.cql("scylla-runtime", "INSERT INTO ifm_ticks_backtest_permission_probe.probe(id) VALUES(1); SELECT id FROM ifm_ticks_backtest_permission_probe.probe WHERE id=1;")
    assert "1" in allowed.stdout
    record("ScyllaRuntimeReadsAndWritesOwnedKeyspace")
    for sql in ["SELECT * FROM ifm_development_denied_probe.probe;",
                "INSERT INTO ifm_development_denied_probe.probe(id) VALUES(1);",
                "DROP KEYSPACE ifm_development_denied_probe;"]:
        denied = instance.cql("scylla-runtime", sql, check=False)
        assert denied.returncode != 0 and "unauthorized" in (denied.stdout + denied.stderr).lower()
    retained = instance.cql("scylla-admin", "SELECT id FROM ifm_development_denied_probe.probe WHERE id=99;")
    assert "99" in retained.stdout
    record("ScyllaRuntimeCannotReadWriteOrDropProtectedKeyspace")
    anonymous = instance.run("docker", "exec", module.NAMES[1], "cqlsh", "--no-color", module.NAMES[1], "9042", "-e", "SELECT release_version FROM system.local;", check=False)
    assert anonymous.returncode != 0 and any(marker in (anonymous.stdout + anonymous.stderr).lower()
        for marker in ["authentication", "credentials", "username", "password"])
    record("ScyllaAnonymousAccessRejected")
    disabled = instance.cql("scylla-bootstrap", "SELECT release_version FROM system.local;", check=False)
    assert disabled.returncode != 0
    record("ScyllaDefaultLoginDisabled")

    try:
        unexpected = Nats()
    except PermissionError:
        record("NatsAnonymousAccessRejected")
    else:
        unexpected.close()
        raise AssertionError("NATS accepted an anonymous connection")
    clients = []
    try:
        runtime = Nats("ifm_backtest_runtime", credentials["nats-runtime"])
        reset = Nats("ifm_backtest_reset", credentials["nats-reset"])
        control = Nats("ifm_backtest_control", credentials["nats-control"])
        clients = [runtime, reset, control]
        name = "BACKTEST_PERMISSION_" + uuid.uuid4().hex[:12].upper()
        control_name = "BACKTEST_CONTROL_" + uuid.uuid4().hex[:12].upper()
        result = reset.request("$JS.API.STREAM.CREATE." + name, {"name": name, "subjects": ["Event.BacktestPermission.>"], "storage": "memory"})
        assert not result.get("error"), result
        assert not runtime.request("$JS.API.STREAM.INFO." + name, {}).get("error")
        record("NatsAuthenticatedRuntimeCanReadRunJetStream")
        assert control.request("$JS.API.STREAM.INFO." + name, {})["error"]["code"] == 404
        assert not control.request("$JS.API.STREAM.CREATE." + control_name, {"name": control_name, "subjects": ["backtest.control.probe.>"], "storage": "memory"}).get("error")
        record("NatsControlAndRunAccountsAreIsolated")
        runtime.require_publish_denied("$JS.API.STREAM.DELETE." + name)
        record("NatsRuntimeCannotDeleteStreams")
        assert reset.request("$JS.API.STREAM.DELETE." + name, {}).get("success")
        assert not control.request("$JS.API.STREAM.INFO." + control_name, {}).get("error")
        assert control.request("$JS.API.STREAM.DELETE." + control_name, {}).get("success")
        record("NatsRunCleanupLeavesControlAccountIntact")
    finally:
        for client in clients:
            client.close()
    with urlopen("http://127.0.0.1:18222/healthz", timeout=5) as response:
        assert response.status == 200
    record("NatsHealthEndpointReady")
    return {"Status": "Passed", "Instance": credentials["instance"], "ContainerIds": containers,
        "Checks": checks, "HistoricalRunsExecuted": 0, "DevelopmentDataTouched": False,
        "ProtectedTargets": "Sentinels inside Backtesting only; actual Development endpoints are never used for mutation tests",
        "PaidData": False, "LiveOrders": False}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--state-directory", type=Path, required=True)
    parser.add_argument("--evidence-directory", type=Path, required=True)
    args = parser.parse_args()
    instance = module.Infrastructure(args.state_directory, args.evidence_directory)
    result = verify(instance)
    output = instance.evidence / "infrastructure-access-verification.json"
    output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"Status": result["Status"], "Passed": len(result["Checks"]), "Evidence": str(output)}))
