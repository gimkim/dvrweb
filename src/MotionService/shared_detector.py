"""One model thread for the service. Each clip owns its decoder and motion state."""
import contextlib
import json
import sys
import threading
from concurrent.futures import ThreadPoolExecutor

import numpy as np
from onnx_person import OnnxPerson


class SharedPerson:
    def __init__(self, executor, options):
        self.executor = executor
        self.model = executor.submit(OnnxPerson, options.model, options.device).result()
        self.version = self.model.version

    @property
    def device(self):
        return self.model.device

    @property
    def compiled(self):
        return self.model.compiled

    @property
    def error(self):
        return self.model.error

    def score(self, frame):
        # At most one outstanding frame per clip. Keep CUDA and CPU fallback on one thread.
        return self.executor.submit(self.model.score, frame).result()


class Job:
    def __init__(self):
        self.lock = threading.Lock()
        self.process = None
        self.cancelled = False

    def attach(self, process):
        with self.lock:
            self.process = process
            if self.cancelled:
                process.kill()

    def detach(self):
        with self.lock:
            self.process = None

    def cancel(self):
        with self.lock:
            self.cancelled = True
            if self.process is not None and self.process.poll() is None:
                self.process.kill()


def serve(options, analyze):
    output = sys.stdout
    gate = threading.Lock()
    active = {}

    def run(key, request, job):
        try:
            if request.get("kind") == "health":
                if person.compiled is not None and not person.error:
                    person.score(np.zeros((320, 544, 3), np.uint8))
                result = dict(ready=person.compiled is not None and not person.error, device=person.device)
            else:
                result = analyze(options, request, person, job)
            line = json.dumps(dict(id=key, result=result), allow_nan=False)
        except Exception:
            line = json.dumps(dict(id=key, result=dict(state="error", error="analysis_failed")))
        with gate:
            del active[key]
            print(line, file=output, flush=True)

    # Keep library diagnostics off the JSON pipe, including during model initialization.
    with contextlib.redirect_stdout(sys.stderr), ThreadPoolExecutor(max_workers=1) as inference:
        person = SharedPerson(inference, options)
        with ThreadPoolExecutor(max_workers=options.jobs) as clips:
            for line in sys.stdin:
                message = json.loads(line)
                key = message["id"]
                with gate:
                    if "cancel" in message:
                        if key in active:
                            active[key].cancel()
                        continue
                    job = active[key] = Job()
                    clips.submit(run, key, message["request"], job)
