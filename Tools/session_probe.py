"""Exercise unlisted Photon rooms with independent development players. Python 3.9+."""
import argparse
import os
from pathlib import Path
import secrets
import subprocess
import tempfile
import time


def scenario(player, mode, rotate=False):
    folder = Path(tempfile.mkdtemp(prefix=f"capshots-{mode}-"))
    print("Mode", mode, "rotation" if rotate else "migration", folder, flush=True)
    processes = {}
    keys = {role: str(secrets.randbelow(2**30) + 1) for role in ("host", "peer", "late")}
    keys["back"] = keys["late"]

    def start(role):
        env = dict(os.environ, CAPSHOTS_PROBE=str(folder), CAPSHOTS_ROLE=role,
                   CAPSHOTS_KEY=keys[role], CAPSHOTS_MODE=str(mode),
                   CAPSHOTS_ROTATE="yes" if rotate else "no")
        processes[role] = subprocess.Popen(
            [str(player), "-screen-fullscreen", "0", "-screen-width", "800",
             "-screen-height", "600", "-logFile", str(folder / (role + ".log"))], env=env)

    def stop(role):
        proc = processes.pop(role)
        if proc.poll() is None:
            proc.kill()
        proc.wait(timeout=15)

    def wait(stage, *roles):
        deadline = time.monotonic() + 210
        while True:
            for role, proc in processes.items():
                error = folder / (role + ".failed")
                if error.exists():
                    raise RuntimeError(error.read_text(encoding="utf-8-sig"))
                if proc.poll() is not None:
                    raise RuntimeError(f"{role} exited before {stage}")
            if all((folder / f"{role}.{stage}").exists() for role in roles):
                print(stage, *roles, flush=True)
                return
            if time.monotonic() > deadline:
                raise TimeoutError(f"{roles} waiting for {stage}, see logs in {folder}")
            time.sleep(0.2)

    try:
        start("host")
        wait("room", "host")
        start("peer")
        wait("playing", "host", "peer")
        if rotate:
            wait("second", "host", "peer")
            return
        start("late")
        wait("playing", "late")
        wait("three", "host", "peer")
        stop("late")
        wait("two", "host", "peer")
        start("back")
        wait("ready", "host", "peer", "back")
        stop("host")
        wait("migrated", "peer", "back")
        results = [(folder / f"{role}.migrated").read_text(encoding="utf-8-sig")
                   for role in ("peer", "back")]
        if sorted(results) != ["client", "server"]:
            raise RuntimeError(f"Invalid post-migration roles {results}")
    finally:
        for role in list(processes):
            stop(role)
        (folder / "host.room").unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("player", type=Path, help="Standalone Development Build executable")
    parser.add_argument("--mode", type=int, choices=range(9))
    args = parser.parse_args()
    executable = args.player.resolve(strict=True)
    if args.mode is None:
        for value in range(9):
            scenario(executable, value)
        scenario(executable, 2, rotate=True)
    else:
        scenario(executable, args.mode)
