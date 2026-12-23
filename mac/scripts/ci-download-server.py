"""A slow file server with ranges, for the smoke test of the downloads list (CI only)."""

import sys
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

DATA = bytes(i * 7 % 251 for i in range(256 * 1024)) * 24  # 6 MB
CHUNK = 64 * 1024


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def do_GET(self):
        start = int(self.headers.get("Range", "bytes=0-").removeprefix("bytes=").split("-")[0])
        self.send_response(206 if "Range" in self.headers else 200)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Disposition", 'attachment; filename="dog-ci.bin"')
        self.send_header("Content-Length", str(len(DATA) - start))
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("ETag", '"dog-1"')
        self.send_header("Last-Modified", "Wed, 16 Dec 2026 12:00:00 GMT")
        if "Range" in self.headers:
            self.send_header("Content-Range", f"bytes {start}-{len(DATA) - 1}/{len(DATA)}")
        self.end_headers()
        try:
            for i in range(start, len(DATA), CHUNK):
                self.wfile.write(DATA[i : i + CHUNK])
                time.sleep(0.05)
        except (BrokenPipeError, ConnectionResetError):
            pass


ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), Handler).serve_forever()
