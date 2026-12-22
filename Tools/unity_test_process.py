"""Measure Unity test XML arrival and process exit against a single deadline."""
import subprocess
import time

# Cold UPM resolution and Burst compilation during shutdown both consume this budget.
DEFAULT_TIMEOUT = 900


def run_unity(command, xml, status, timeout=DEFAULT_TIMEOUT):
    """Return a CompletedProcess. XML presence alone says nothing about success."""
    status.update(exit=None, timeout=False, timeoutSeconds=timeout, timeoutPhase=None,
                  xmlObservedSeconds=None, afterXmlSeconds=None)
    started = time.monotonic()
    deadline = started + timeout
    observed = None
    try:
        with subprocess.Popen(command) as child:
            try:
                while True:
                    remaining = deadline - time.monotonic()
                    # Stop polling the filesystem once Unity has emitted the result.
                    wait = remaining if observed is not None else min(0.25, remaining)
                    try:
                        child.wait(timeout=max(0, wait))
                    except subprocess.TimeoutExpired:
                        pass
                    if observed is None and xml.is_file():
                        observed = time.monotonic()
                    if child.returncode is not None:
                        status["exit"] = child.returncode
                        return subprocess.CompletedProcess(command, child.returncode)
                    if time.monotonic() >= deadline:
                        status.update(timeout=True, timeoutPhase=(
                            "before_xml" if observed is None else "after_xml"))
                        raise subprocess.TimeoutExpired(command, timeout)
            except BaseException:
                child.kill()
                raise
    finally:
        finished = time.monotonic()
        status["seconds"] = round(finished - started, 3)
        if observed is not None:
            status["xmlObservedSeconds"] = round(observed - started, 3)
            status["afterXmlSeconds"] = round(finished - observed, 3)
