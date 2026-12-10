"""Minimal ALICE decision server for testing the Unity arena.

Standard library only. Run on the laptop:
    python alice_server.py --host 0.0.0.0 --port 8000
Then set AliceNpcBrain.serverUrl to http://<laptop-lan-ip>:8000/decide
"""

import argparse
import json
import random
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

ARENA_HALF = 17.0
COLLECT_RADIUS = 2.5
GUARD_POSTS = [(-5.0, 0.0), (5.0, 5.0), (0.0, -6.0)]

npc_memory = {}


def random_point():
    return {"x": random.uniform(-ARENA_HALF, ARENA_HALF), "y": 0.0, "z": random.uniform(-ARENA_HALF, ARENA_HALF)}


def decision(action, thought, target=None, say=""):
    result = {"action": action, "thought": thought, "say": say}
    if target is not None:
        result["target"] = target
    return result


def decide_collector(state, memory):
    if state.get("has_nearest_resource"):
        distance = state.get("nearest_resource_distance", -1)
        name = state.get("nearest_resource_name", "resource")
        if distance <= COLLECT_RADIUS:
            return decision("collect", f"{name} is right here, grabbing it.", say="Got one!")
        return decision("collect", f"Heading to {name} ({distance:.1f}m).")
    return decision("patrol", "No resources left, waiting for respawn.")


def decide_scout(state, memory):
    if state.get("last_action_result") == "blocked":
        return decision("move_to", "Path blocked, trying another street.", random_point())
    if random.random() < 0.3:
        return decision("move_to", "Exploring an unknown area.", random_point())
    return decision("patrol", "Scouting the next checkpoint.")


def decide_guard(state, memory):
    others = state.get("other_npcs") or []
    close = [o for o in others if o.get("distance", 99) < 4.0]
    if close:
        return decision("idle", f"Watching {close[0].get('npc_id')}.", say="Halt, who goes there?")

    finished_walk = state.get("last_action") == "move_to" and state.get("last_action_result") != "in_progress"
    if "post" not in memory or finished_walk:
        memory["post"] = (memory.get("post", -1) + 1) % len(GUARD_POSTS)
    x, z = GUARD_POSTS[memory["post"]]
    return decision("move_to", f"Walking to guard post {memory['post'] + 1}.", {"x": x, "y": 0.0, "z": z})


ROLE_HANDLERS = {"collector": decide_collector, "scout": decide_scout, "guard": decide_guard}


def decide(state):
    npc_id = state.get("npc_id", "unknown")
    memory = npc_memory.setdefault(npc_id, {})
    handler = ROLE_HANDLERS.get(str(state.get("role", "")).lower(), decide_scout)
    return handler(state, memory)


class AliceHandler(BaseHTTPRequestHandler):
    def _send_json(self, code, payload):
        body = json.dumps(payload).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        self._send_json(200, {"status": "ok", "npcs": sorted(npc_memory)})

    def do_POST(self):
        try:
            length = int(self.headers.get("Content-Length", 0))
            state = json.loads(self.rfile.read(length) or b"{}")
        except (ValueError, json.JSONDecodeError) as e:
            self._send_json(400, {"error": f"invalid json: {e}"})
            return

        result = decide(state)
        pos = state.get("position") or {}
        print(
            f"{time.strftime('%H:%M:%S')} {state.get('npc_id')}({state.get('role')}) "
            f"pos=({pos.get('x', 0):.1f},{pos.get('z', 0):.1f}) last={state.get('last_action')}/"
            f"{state.get('last_action_result')} score={state.get('score')} -> {result['action']}: {result['thought']}",
            flush=True,
        )
        self._send_json(200, result)

    def log_message(self, format, *args):
        pass


def main():
    parser = argparse.ArgumentParser(description="Minimal ALICE decision server")
    parser.add_argument("--host", default="0.0.0.0")
    parser.add_argument("--port", type=int, default=8000)
    args = parser.parse_args()

    server = ThreadingHTTPServer((args.host, args.port), AliceHandler)
    print(f"ALICE test server on http://{args.host}:{args.port}/decide (Ctrl+C to stop)", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
