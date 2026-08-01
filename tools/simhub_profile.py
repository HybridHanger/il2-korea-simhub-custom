"""Safe helpers for updating SimHub's JSON settings file."""

import json
import os
import shutil
import tempfile


def load_json(path):
    with open(path, "r", encoding="utf-8") as handle:
        return json.load(handle)


def write_json_safely(path, data):
    """Back up the previous settings and atomically replace them after encoding."""
    backup_path = path + ".bak"
    shutil.copy2(path, backup_path)
    directory = os.path.dirname(path)
    fd, temporary_path = tempfile.mkstemp(prefix=".simhub-", suffix=".json", dir=directory)
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as handle:
            json.dump(data, handle, indent=2)
            handle.flush()
            os.fsync(handle.fileno())
        os.replace(temporary_path, path)
    except Exception:
        if os.path.exists(temporary_path):
            os.unlink(temporary_path)
        raise
