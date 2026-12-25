# Stand-in for a local model so the demo is repeatable. Answers like Ollama's /api/chat.
import json, re, http.server
FIXES = {
    "i dont think we can make it tomorow": "I don't think we can make it tomorrow.",
}
POLITE = {
    "I don't think we can make it tomorrow.": "I'm so sorry, but I don't think we'll be able to make it tomorrow.",
    "i dont think we can make it tomorow": "I'm so sorry, but I don't think we'll be able to make it tomorrow.",
}
PREDICT = {"Can you send me the": "slides before the meeting?"}
class H(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        user = body['messages'][-1]['content']
        m = re.search(r"<typed>(.*)</typed>", user, re.S)
        if m:
            out = PREDICT.get(m.group(1).strip(), "")
        else:
            text = re.search(r"<text>\n(.*)\n</text>", user, re.S).group(1)
            if "polite" in user: out = POLITE.get(text, text)
            else: out = FIXES.get(text, text)
        data = json.dumps({"message": {"role": "assistant", "content": out}}).encode()
        self.send_response(200); self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(data))); self.end_headers(); self.wfile.write(data)
    def log_message(self, *a): pass
http.server.HTTPServer(('127.0.0.1', 11434), H).serve_forever()
