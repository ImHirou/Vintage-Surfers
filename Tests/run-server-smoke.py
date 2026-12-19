#!/usr/bin/env python3
"""Create a Vintage Surfers world on a disposable dedicated server from the release ZIP, inspect the generated road
in real chunks, then stop the server cleanly.

Usage: Tests/run-server-smoke.py [--data DIR] [--length BLOCKS]
Build the release first (./build.sh). VINTAGE_STORY must point at the game.
"""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time

parser = argparse.ArgumentParser()
parser.add_argument("--data", help="data directory to create the world in (default: a new temporary directory)")
parser.add_argument("--length", type=int, default=640, help="how many blocks of track to inspect")
args = parser.parse_args()

repo = Path(__file__).resolve().parent.parent
game = Path(os.environ["VINTAGE_STORY"]).resolve()
manifest = json.loads((repo / "VintageSurfers/modinfo.json").read_text())
archive = repo / f"Releases/{manifest['modid']}_{manifest['version']}.zip"
if not archive.exists():
    raise SystemExit(f"Missing {archive}. Run ./build.sh first.")

data = Path(args.data) if args.data else Path(tempfile.mkdtemp(prefix="vintagesurfers-smoke-"))
if data.exists() and any(data.iterdir()):
    shutil.rmtree(data)
(data / "Mods").mkdir(parents=True)
shutil.copy2(archive, data / "Mods")
log = data / "server-console.log"
print(f"Test data and logs: {data}", flush=True)


def wait_for(pattern, timeout, process, after=0):
    """Waits for the first match in the server log at or after the offset `after` (the log only grows)."""
    deadline = time.monotonic() + timeout
    regex = re.compile(pattern)
    while True:
        text = log.read_text(errors="replace")
        match = regex.search(text, after)
        if match:
            return match
        if process.poll() is not None:
            raise RuntimeError(f"Server exited while waiting for {pattern!r}. See {log}")
        if time.monotonic() >= deadline:
            raise TimeoutError(f"Timed out waiting for {pattern!r}. See {log}")
        time.sleep(0.5)


def command(process, text):
    process.stdin.write(text + "\n")
    process.stdin.flush()


with log.open("w") as output:
    process = subprocess.Popen(
        ["dotnet", str(game / "VintagestoryServer.dll"), "--dataPath", str(data),
         "--ip", "127.0.0.1", "--port", "42433", "--withconfig",
         json.dumps({"PassTimeWhenEmpty": True, "AdvertiseServer": False, "MaxChunkRadius": 4, "MaxClients": 1,
                     "WorldConfig": {"PlayStyle": "vintagesurfers", "WorldType": "standard",
                                     "WorldName": "Vintage Surfers smoke test"}})],
        cwd=game, stdin=subprocess.PIPE, stdout=output, stderr=subprocess.STDOUT, text=True,
    )
    try:
        started = time.monotonic()
        wait_for(r"Entering runphase RunGame", 300, process)
        print(f"RunGame after {time.monotonic() - started:.0f} s", flush=True)

        text = log.read_text(errors="replace")
        assert "Playstyle: vintagesurfers" in text, "The world was not created with the vintagesurfers playstyle"
        spawn = re.search(r"\[vintagesurfers\] lobby spawn at (-?\d+), (\d+), (-?\d+) \(deck (\d+)\)", text)
        assert spawn, "Lobby spawn was not set"
        assert int(spawn.group(2)) == int(spawn.group(4)) + 1, "Players must spawn on the deck"
        assert "Generation frustum installed" in text, "The chunk loading frustum was not installed"

        time.sleep(1)
        command(process, "/vsurf track info 2000")
        info = wait_for(r"origin=\(.*?\) deckY=\d+.*?(?:\n  s .*)+", 30, process)
        print(info.group(0), flush=True)

        time.sleep(0.5)
        command(process, f"/vsurf track stats 0 {args.length}")
        stats = wait_for(r"\[vintagesurfers\] track stats 0\.\.\d+: checked=(\d+) unloaded=(\d+) paved=([\d.]+)% "
                         r"clear=([\d.]+)% wet=(\d+)(.*)", 600, process)
        print(stats.group(0), flush=True)
        checked, unloaded, paved, clear, wet = (int(stats.group(1)), int(stats.group(2)), float(stats.group(3)),
                                               float(stats.group(4)), int(stats.group(5)))
        assert checked >= args.length * 9 * 0.99, f"Only {checked} lane positions were checked"
        assert unloaded == 0, f"{unloaded} lane positions were in unloaded chunks"
        assert paved >= 99.0, f"Only {paved}% of the lanes are paved"
        assert clear >= 99.0, f"Only {clear}% of the lanes are clear above the deck"
        assert wet == 0, f"{wet} lane positions have liquid on them"

        # Obstacles: their Collision API colliders must sit where the layout puts them, turned with the track. The
        # corner probes of long obstacles fail on a diagonal if the collider is not rotated with the heading.
        segments = [(float(a), float(b), float(h)) for a, b, h in
                    re.findall(r"s\s+(-?[\d.]+) → \s*(-?[\d.]+): heading\s+([+-]?[\d.]+)°", info.group(0))]
        diagonal = next(((a, b, h) for a, b, h in segments if abs(h) >= 5), None)
        assert diagonal, "No diagonal segment in the first 2 km of track"
        ranges = [(80, 260), (diagonal[0] + 30, min(diagonal[1] - 6, diagonal[0] + 210))]
        # Each answer is awaited after the previous one: lines repeat (the log and the command echo).
        cursor = 0
        for start, end in ranges:
            command(process, f"/vsurf debug obstacles 4242 {start:.0f} {end:.0f}")
            spawned = wait_for(rf"debug obstacles: spawned (\d+) of (\d+) between {start:.0f} and {end:.0f}", 300, process, cursor)
            cursor = spawned.end()
            assert int(spawned.group(1)) == int(spawned.group(2)) > 0, f"Spawned {spawned.group(1)} of {spawned.group(2)} obstacles"
            command(process, f"/vsurf debug colliders 4242 {start:.0f} {end:.0f}")
            check = wait_for(rf"collider check {start:.0f}\.\.{end:.0f}: obstacles=(\d+) inside=(\d+)/(\d+) "
                             r"outside=(\d+)/(\d+) corners=(\d+)/(\d+) maxHeading=([\d.]+)° (.*)", 60, process, cursor)
            cursor = check.end()
            print(check.group(0), flush=True)
            assert check.group(9) == "ok", "Collider check failed: " + check.group(9)
            command(process, "/vsurf debug clear")
            # The console merges commands that arrive together: wait for the answer before the next one.
            cursor = wait_for(r"removed \d+ debug obstacles", 30, process, cursor).end()
            time.sleep(0.5)
            # Removing an obstacle must take its colliders with it (Entity.Die alone only marks an entity dead).
            command(process, f"/vsurf debug colliders 4242 {start:.0f} {end:.0f}")
            after = wait_for(rf"collider check {start:.0f}\.\.{end:.0f}: obstacles=(\d+) inside=(\d+)/(\d+)", 60, process, cursor)
            cursor = after.end()
            assert int(after.group(2)) == 0, f"{after.group(2)} of {after.group(3)} collider probes still hit after clearing"
            print(f"cleared {start:.0f}..{end:.0f}: no colliders left ({after.group(3)} probes)", flush=True)
            time.sleep(0.5)
        print(f"Diagonal segment used: {diagonal}", flush=True)

        lines = log.read_text(errors="replace").splitlines()
        problems = [line for line in lines
                    if "An error was thrown" in line or line.startswith("Exception ")
                    or ("vintagesurfers" in line.lower() and ("error" in line.lower() or "warning" in line.lower()))]
        assert not problems, f"{len(problems)} errors or warnings, first ones:\n" + "\n".join(problems[:10])

        process.communicate("/stop\n", timeout=60)
        assert process.returncode == 0, f"Server exit code: {process.returncode}"
        assert "Stopped the server!" in log.read_text(errors="replace"), "Server did not stop gracefully"
        print(f"PASS vintagesurfers playstyle world created; spawn on the lobby; {args.length} blocks of road paved, "
              "clear and dry; clean shutdown")
    finally:
        if process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=15)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
