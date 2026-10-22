"""Exercise real WinHTTP against a loopback WebSocket; no third-party packages."""
import base64
import hashlib
import http.server
import json
import struct
import subprocess
import sys
import threading


class Server(http.server.ThreadingHTTPServer):
    daemon_threads = True


class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def frame(self, opcode, payload):
        size = len(payload)
        header = bytes([0x80 | opcode, size]) if size < 126 else bytes([0x80 | opcode, 126]) + struct.pack("!H", size)
        self.wfile.write(header + payload)
        self.wfile.flush()

    def do_GET(self):
        if self.path != "/ws":
            self.send_error(404)
            return
        self.connection.settimeout(15)
        key = self.headers["Sec-WebSocket-Key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
        accept = base64.b64encode(hashlib.sha1(key.encode()).digest()).decode()
        self.send_response(101)
        self.send_header("Upgrade", "websocket")
        self.send_header("Connection", "Upgrade")
        self.send_header("Sec-WebSocket-Accept", accept)
        self.end_headers()
        try:
            while True:
                header = self.rfile.read(2)
                if len(header) != 2:
                    return
                opcode = header[0] & 15
                size = header[1] & 127
                if size == 126:
                    size = struct.unpack("!H", self.rfile.read(2))[0]
                elif size == 127:
                    size = struct.unpack("!Q", self.rfile.read(8))[0]
                if size > 4096 or not header[1] & 128:
                    raise ValueError("Unexpected client frame")
                mask = self.rfile.read(4)
                payload = self.rfile.read(size)
                payload = bytes(value ^ mask[i % 4] for i, value in enumerate(payload))
                if opcode == 8:
                    self.frame(8, payload)
                    return
                if opcode == 9:
                    self.frame(10, payload)
                elif opcode == 1:
                    message = json.loads(payload)
                    if message.get("type") == "browserLuaCapabilities":
                        scene = {"type": "drawCommands", "commands": [
                            {"type": "drawText", "text": "transport fixture"}]}
                        self.frame(1, json.dumps(scene).encode())
        except (ConnectionError, TimeoutError):
            pass
        finally:
            self.close_connection = True


with Server(("127.0.0.1", 0), Handler) as server:
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        result = subprocess.run([*sys.argv[1:], str(server.server_port)], timeout=20)
    finally:
        server.shutdown()
        thread.join()
    sys.exit(result.returncode)
