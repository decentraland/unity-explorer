"""Unity login and Launcher handoff helpers reused from the #2052 hosted proof."""

import os
from pathlib import Path
import re
from threading import Event
import time
from urllib.parse import parse_qs, urlsplit
import winreg

import psutil
from watchdog.events import FileSystemEventHandler

from rpc_base import rpc, tool


def status(message):
    print(message, flush=True)


def get_session(player):
    for _ in range(90):
        assert player.poll() is None, "Unity stopped during startup"
        try:
            _, session = rpc("initialize", {
                "protocolVersion": "2025-06-18", "capabilities": {},
                "clientInfo": {"name": "wallet-handoff-qa", "version": "1"}
            })
            rpc("notifications/initialized", {}, session, notify=True)
            return session
        except (OSError, RuntimeError):
            time.sleep(1)
    raise RuntimeError("The Unity QA interface did not start")


def elements(session):
    return tool(session, "ui_list", {"stack": "ugui"})["elements"]


def click(session, items, partial):
    target = next((e for e in items if partial.lower() in e.get("path", "").lower()
                   and e.get("kind") == "button" and e.get("interactable", True)), None)
    if target is None:
        return False
    tool(session, "ui_click", {"path": target["path"]})
    time.sleep(0.55)
    return True


def native_request(session, player, path):
    actions = set()
    for _ in range(80):
        assert player.poll() is None, "Unity exited while opening sign-in"
        if path.is_file():
            url = path.read_text(encoding="utf-8-sig").strip()
            parts = urlsplit(url)
            query = parse_qs(parts.query, keep_blank_values=True)
            assert parts.scheme == "https" and parts.netloc == "dcl.dev"
            assert parts.path.startswith("/auth/requests/")
            assert query["flow"] == ["deeplink"] and "bridgeOnly" in query
            assert query["loginMethod"][0].lower() == "metamask"
            status("Unity generated the live dcl.dev MetaMask deep-link request")
            return url
        current = elements(session)
        for control in ("AltTesterPrefab/AltDialog/Dialog/CloseButton", "CloseButton",
                        "Metamask.Button", "LogInOrSignup", "MoreOptions.Button"):
            if control not in actions and click(session, current, control):
                actions.add(control)
                break
        time.sleep(0.75)
    raise RuntimeError("Unity did not open the MetaMask request")


def registered_launcher():
    with winreg.OpenKey(winreg.HKEY_CLASSES_ROOT, r"decentraland\shell\open\command") as handle:
        command = winreg.QueryValueEx(handle, "")[0]
    target = re.match(r'^"([^"]+\.exe)"', command, re.I)
    assert target and Path(target.group(1)).is_file() and "%1" in command
    filename = Path(target.group(1)).name
    assert filename.lower() in {"dcl_launcher.exe", "decentraland.exe", "decentralandlauncher.exe"}, filename
    return Path(target.group(1))


def explorer_pids(launcher):
    excluded = os.path.normcase(str(launcher))
    matching = []
    for proc in psutil.process_iter(["pid", "exe", "name"]):
        binary = proc.info["exe"]
        if proc.info["name"].lower() == "decentraland.exe" and (not binary or os.path.normcase(binary) != excluded):
            matching.append(proc.info["pid"])
    return sorted(matching)


class BridgeEvents(FileSystemEventHandler):
    def __init__(self, path):
        self.path = os.path.normcase(str(path))
        self.created = Event()
        self.deleted = Event()

    def on_created(self, event):
        if os.path.normcase(event.src_path) == self.path:
            self.created.set()

    def on_deleted(self, event):
        if os.path.normcase(event.src_path) == self.path:
            self.deleted.set()
