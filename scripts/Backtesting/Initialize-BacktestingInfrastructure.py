"""Provision only the three explicitly owned local Backtesting Docker services.

No image pull, Development restart, historical acquisition or trading execution.
Secrets stay outside the repository and are never included in reports or output.
"""
from __future__ import annotations
import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import secrets
import socket
import subprocess
import time
import uuid

ROOT = Path(__file__).resolve().parents[2]
NAMES = ("ifm-backtest-postgres", "ifm-backtest-scylla", "ifm-backtest-nats")
IMAGES = ("postgres:17.2", "scylladb/scylla:6.2.2", "nats:2.12")
OWNER = "com.tomasai.ifm.instance"


class Infrastructure:
    def __init__(self, state: Path, evidence: Path):
        self.state, self.evidence = state.resolve(), evidence.resolve()
        if self.state.is_relative_to(ROOT):
            raise ValueError("Secrets must be outside the repository.")
        if self.state.exists() and any(self.state.iterdir()) and not (self.state / "credentials.json").is_file():
            raise ValueError("Refusing to change permissions on a nonempty unowned secrets directory.")
        self.state.mkdir(parents=True, exist_ok=True)
        self.evidence.mkdir(parents=True, exist_ok=True)
        if os.name == "nt":
            sid = subprocess.run(["powershell.exe", "-NoProfile", "-Command",
                "[Security.Principal.WindowsIdentity]::GetCurrent().User.Value"], check=True, capture_output=True, text=True).stdout.strip()
            subprocess.run(["icacls", str(self.state), "/inheritance:r", "/grant:r", f"*{sid}:(OI)(CI)F",
                            "/grant:r", "*S-1-5-18:(OI)(CI)F"], check=True, capture_output=True)
        path = self.state / "credentials.json"
        if path.exists():
            self.credentials = json.loads(path.read_text(encoding="utf-8"))
        else:
            self.credentials = {"instance": uuid.uuid4().hex,
                **{key: secrets.token_hex(32) for key in ["pg-admin", "pg-control", "pg-reset", "pg-runtime",
                    "scylla-admin", "scylla-reset", "scylla-runtime", "scylla-disabled", "nats-control", "nats-reset", "nats-runtime"]}}
            path.write_text(json.dumps(self.credentials), encoding="utf-8")
        if not re.fullmatch(r"[a-f0-9]{32}", self.credentials.get("instance", "")) or any(
                not re.fullmatch(r"[a-f0-9]{64}", value) for key, value in self.credentials.items() if key != "instance"):
            raise ValueError("Invalid infrastructure credential format; no container was changed.")
        self.env = dict(os.environ, IFM_BACKTEST_INSTANCE=self.credentials["instance"], IFM_BACKTEST_SECRETS=self.state.as_posix())

    def run(self, *args: str, stdin: str | None = None, check: bool = True) -> subprocess.CompletedProcess:
        result = subprocess.run(args, cwd=ROOT, env=self.env, input=stdin, capture_output=True, text=True, timeout=90)
        if check and result.returncode:
            text = result.stderr + result.stdout
            for value in self.credentials.values():
                text = text.replace(value, "[redacted]")
            raise RuntimeError(f"{args[0]} operation failed: {text[-3000:]}")
        return result

    def inspect(self, name: str) -> dict | None:
        result = self.run("docker", "inspect", name, check=False)
        return json.loads(result.stdout)[0] if result.returncode == 0 else None

    def prepare(self):
        for image in IMAGES:
            self.run("docker", "image", "inspect", image)  # --pull never below
        for kind, names in [("volume", ["ifm-backtest-postgres-data", "ifm-backtest-scylla-data", "ifm-backtest-nats-data"]),
                            ("network", ["ifm-backtest-private"])]:
            for name in names:
                existing = self.run("docker", kind, "inspect", name, check=False)
                if existing.returncode == 0 and json.loads(existing.stdout)[0].get("Labels", {}).get(OWNER) != self.credentials["instance"]:
                    raise ValueError(f"Refusing an existing unowned Backtesting {kind}: {name}")
        for name, port in zip(NAMES, [15432, 19042, 14222]):
            row = self.inspect(name)
            if row:
                if row["Config"].get("Labels", {}).get(OWNER) != self.credentials["instance"]:
                    raise ValueError(f"Refusing an existing unowned container: {name}")
            else:
                with socket.socket() as probe:
                    probe.bind(("127.0.0.1", port))
        for key in ["pg-admin", "pg-control", "pg-reset", "pg-runtime"]:
            (self.state / f"{key}.pass").write_text(self.credentials[key], encoding="utf-8")
        for key, user, password in [("scylla-admin", "ifm_backtest_admin", self.credentials["scylla-admin"]),
            ("scylla-runtime", "ifm_backtest_runtime", self.credentials["scylla-runtime"]),
            ("scylla-reset", "ifm_backtest_reset", self.credentials["scylla-reset"]), ("scylla-bootstrap", "cassandra", "cassandra")]:
            (self.state / f"{key}.credentials").write_text(f"[PlainTextAuthProvider]\nusername = {user}\npassword = {password}\n", encoding="utf-8")
        c = self.credentials
        config = {"server_name": "ifm-backtest-nats", "port": 4222, "http_port": 8222,
            "jetstream": {"store_dir": "/data", "max_memory_store": 134217728, "max_file_store": 10737418240},
            "accounts": {"BACKTEST_CONTROL": {"jetstream": "enabled", "users": [
                {"user": "ifm_backtest_control", "password": c["nats-control"]}]},
                "BACKTEST_RUN_BOOTSTRAP": {"jetstream": "enabled", "users": [
                    {"user": "ifm_backtest_reset", "password": c["nats-reset"]},
                    {"user": "ifm_backtest_runtime", "password": c["nats-runtime"], "permissions": {
                        "publish": {"allow": [">"], "deny": ["$JS.API.STREAM.DELETE.>", "$JS.API.STREAM.PURGE.>", "backtest.control.>"]},
                        "subscribe": {"allow": [">"], "deny": ["backtest.control.>"]}}}]}}}
        (self.state / "nats.conf").write_text(json.dumps(config, indent=2), encoding="utf-8")

    def postgres(self, user: str, key: str, database: str, sql: str, check=True):
        if user not in ["ifm_backtest_admin", "ifm_backtest_control", "ifm_backtest_reset", "ifm_backtest_runtime"]:
            raise ValueError("Unknown Backtesting role")
        if key not in ["pg-admin", "pg-control", "pg-reset", "pg-runtime"]:
            raise ValueError("Unknown credential file")
        if not re.fullmatch(r"postgres|ifm_backtest_[a-z0-9_]+|ifm_development_denied_probe", database):
            raise ValueError("Refusing a database outside the explicit Backtesting namespace")
        return self.run("docker", "exec", "-i", NAMES[0], "sh", "-c",
            f'PGPASSWORD="$(cat /run/ifm-secrets/{key}.pass)" exec psql -XqAt -v ON_ERROR_STOP=1 -U {user} -d {database}', stdin=sql, check=check)

    def cql(self, key: str, text: str, check=True):
        if key not in ["scylla-admin", "scylla-runtime", "scylla-reset", "scylla-bootstrap"]:
            raise ValueError("Unknown Backtesting role")
        # SQL is supplied on stdin, so generated passwords never appear in process arguments.
        result = self.run("docker", "exec", "-i", NAMES[1], "cqlsh", "--no-color", "--credentials",
            f"/run/ifm-clients/{key}.credentials", NAMES[1], "9042", stdin=text, check=False)
        if any(marker in result.stderr + result.stdout for marker in ["Error from server:", "SyntaxException", "InvalidRequest:"]):
            result.returncode = result.returncode or 2
        if check and result.returncode:
            message = result.stderr + result.stdout
            for value in self.credentials.values():
                message = message.replace(value, "[redacted]")
            raise RuntimeError("Backtesting CQL operation failed: " + message[-2000:])
        return result

    def initialize_roles(self):
        self.run("docker", "exec", NAMES[1], "install", "-d", "-m", "700", "/run/ifm-clients")
        for key in ["scylla-admin", "scylla-reset", "scylla-runtime", "scylla-bootstrap"]:
            self.run("docker", "exec", NAMES[1], "install", "-m", "600",
                     f"/run/ifm-secrets/{key}.credentials", f"/run/ifm-clients/{key}.credentials")
        deadline = time.monotonic() + 180
        while time.monotonic() < deadline:
            pg = self.postgres("ifm_backtest_admin", "pg-admin", "postgres", "SELECT 1;", check=False)
            cql = self.cql("scylla-admin", "SELECT release_version FROM system.local;", check=False)
            bootstrap = self.cql("scylla-bootstrap", "SELECT release_version FROM system.local;", check=False) if cql.returncode else cql
            if pg.returncode == 0 and bootstrap.returncode == 0:
                break
            time.sleep(3)
        else:
            raise TimeoutError("Backtesting database startup/authentication did not become available.")
        for role, key in [("control", "pg-control"), ("reset", "pg-reset"), ("runtime", "pg-runtime")]:
            self.postgres("ifm_backtest_admin", "pg-admin", "postgres",
                f"DO $$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname='ifm_backtest_{role}') THEN "
                f"CREATE ROLE ifm_backtest_{role} LOGIN NOSUPERUSER {'CREATEDB' if role == 'reset' else 'NOCREATEDB'} "
                f"PASSWORD '{self.credentials[key]}'; END IF; END $$;")
        for database, role in [("ifm_backtest_control", "control"), ("ifm_backtest_permission_probe", "reset"), ("ifm_development_denied_probe", "admin")]:
            self.postgres("ifm_backtest_admin", "pg-admin", "postgres",
                f"SELECT 'CREATE DATABASE {database} OWNER ifm_backtest_{role}' WHERE NOT EXISTS "
                f"(SELECT FROM pg_database WHERE datname='{database}') \\gexec\nREVOKE ALL ON DATABASE {database} FROM PUBLIC;")
        self.postgres("ifm_backtest_admin", "pg-admin", "ifm_backtest_permission_probe", """
            GRANT CONNECT ON DATABASE ifm_backtest_permission_probe TO ifm_backtest_runtime;
            CREATE TABLE IF NOT EXISTS public.backtest_permission_probe(id int PRIMARY KEY);
            GRANT USAGE ON SCHEMA public TO ifm_backtest_runtime;
            GRANT SELECT,INSERT,UPDATE,DELETE ON public.backtest_permission_probe TO ifm_backtest_runtime;
            """)
        if cql.returncode:
            self.cql("scylla-bootstrap", f"CREATE ROLE IF NOT EXISTS ifm_backtest_admin WITH PASSWORD='{self.credentials['scylla-admin']}' AND LOGIN=true AND SUPERUSER=true;")
        self.cql("scylla-admin", f"""
            CREATE ROLE IF NOT EXISTS ifm_backtest_runtime WITH PASSWORD='{self.credentials['scylla-runtime']}' AND LOGIN=true AND SUPERUSER=false;
            CREATE ROLE IF NOT EXISTS ifm_backtest_reset WITH PASSWORD='{self.credentials['scylla-reset']}' AND LOGIN=true AND SUPERUSER=false;
            GRANT CREATE ON ALL KEYSPACES TO ifm_backtest_reset;
            CREATE KEYSPACE IF NOT EXISTS ifm_ticks_backtest_permission_probe WITH replication={{'class':'SimpleStrategy','replication_factor':1}};
            CREATE KEYSPACE IF NOT EXISTS ifm_development_denied_probe WITH replication={{'class':'SimpleStrategy','replication_factor':1}};
            CREATE TABLE IF NOT EXISTS ifm_ticks_backtest_permission_probe.probe(id int PRIMARY KEY);
            GRANT SELECT ON KEYSPACE ifm_ticks_backtest_permission_probe TO ifm_backtest_runtime;
            GRANT MODIFY ON KEYSPACE ifm_ticks_backtest_permission_probe TO ifm_backtest_runtime;
            ALTER ROLE cassandra WITH PASSWORD='{self.credentials['scylla-disabled']}' AND LOGIN=false;
            """)

    def provision(self):
        baseline = {name: self.inspect(name) for name in ["ifm_db", "ifm-scylladb", "ifm-nats-server"]}
        self.prepare()
        self.run("docker", "compose", "-f", str(ROOT / "Docker/Backtesting/docker-compose.yml"), "up", "-d", "--pull", "never", "--no-build")
        print("Dedicated Backtesting containers started; waiting for database authentication.", flush=True)
        self.initialize_roles()
        containers = []
        for name in NAMES:
            row = self.inspect(name)
            containers.append({"Name": name, "Id": row["Id"], "ImageId": row["Image"], "State": row["State"]["Status"],
                "Ports": row["NetworkSettings"]["Ports"], "Volumes": [m["Name"] for m in row["Mounts"] if m["Type"] == "volume"]})
        unchanged = all(self.inspect(name)["Id"] == before["Id"] and self.inspect(name)["State"]["StartedAt"] == before["State"]["StartedAt"]
                        for name, before in baseline.items() if before)
        if not unchanged:
            raise RuntimeError("Development container identity/start time changed during provisioning.")
        report = {"ObservedUtc": datetime.now(timezone.utc).isoformat(), "Instance": self.credentials["instance"],
            "Containers": containers, "DevelopmentContainersUnchanged": unchanged, "AccessVerification": "Pending",
            "SecretDirectory": str(self.state), "PaidData": False, "LiveOrders": False}
        (self.evidence / "infrastructure.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        print(json.dumps({"Containers": [r["Name"] for r in containers], "DevelopmentUnchanged": unchanged,
                          "Evidence": str(self.evidence / "infrastructure.json")}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--state-directory", type=Path, required=True)
    parser.add_argument("--evidence-directory", type=Path, required=True)
    args = parser.parse_args()
    Infrastructure(args.state_directory, args.evidence_directory).provision()
