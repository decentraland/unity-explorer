"""Hosted Windows player evidence. This wallet can sign only a Decentraland login."""

import base64
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import time
from urllib.parse import parse_qs, urlsplit

from playwright.sync_api import TimeoutError as BrowserTimeout, sync_playwright
from watchdog.observers import Observer

import ethkeys
from flows2830 import exercise_flows
from prepare2830 import create_disposable_profiles, prepare_player
from rpc_base import rpc
from unity2830 import BridgeEvents, elements, explorer_pids, get_session, native_request, registered_launcher


GATEWAY = "https://dcl.dev"
OUTPUT = Path("evidence").resolve()
TEMP = Path(os.environ["RUNNER_TEMP"])
OUTPUT.mkdir(exist_ok=True)
UNITY_LOG = TEMP / "unity-2830.log"


def screen(session, name):
    result, _ = rpc("tools/call", {
        "name": "screenshot", "arguments": {"maxWidth": 1440, "quality": "png"},
    }, session)
    item = next(block for block in result["content"] if block["type"] == "image")
    data = base64.b64decode(item["data"], validate=True)
    assert data.startswith(b"\x89PNG\r\n\x1a\n")
    path = OUTPUT / f"{name}.png"
    path.write_bytes(data)
    return path


def request_id(url):
    parts = urlsplit(url)
    assert parts.scheme == "https" and parts.netloc == "dcl.dev"
    match = re.fullmatch(r"/auth/requests/([0-9a-fA-F-]{36})", parts.path)
    assert match, "Unity did not generate a live dcl.dev auth request URL"
    return match.group(1)


class Browser:
    def __init__(self, browser_context, wallet_address, wallet_key, request_file, facts):
        self.context = browser_context
        self.address = wallet_address
        self.key = wallet_key
        self.request_file = request_file
        self.facts = facts
        self.login_allowed = True
        self.context.expose_binding("qaWalletRequest", self.wallet_request)
        self.context.add_init_script("""if (location.origin === 'https://dcl.dev') {
          window.ethereum = { isMetaMask:true, request: x => window.qaWalletRequest(x), on(){}, removeListener(){} };
        }""")
        self.page = self.context.new_page()

    def wallet_request(self, source, args):
        if urlsplit(source["frame"].url).netloc != "dcl.dev":
            raise ValueError("Unexpected wallet request origin")
        method = args.get("method")
        if method in ("eth_accounts", "eth_requestAccounts"):
            return [self.address]
        if method == "eth_chainId":
            return "0x1"
        if method == "net_version":
            return "1"
        if method == "personal_sign" and self.login_allowed:
            encoded, owner = args["params"]
            message = bytes.fromhex(encoded[2:]).decode()
            if owner.lower() == self.address.lower() and re.fullmatch(
                r"Decentraland Login\nEphemeral address: 0x[0-9a-fA-F]{40}\nExpiration: [0-9T:.Z-]+", message
            ):
                self.facts["wallet_signed_login_message"] = True
                return ethkeys.personal_sign(self.key, message)
        self.facts["blocked_wallet_operations"] += 1
        raise ValueError("The disposable wallet only supports the Decentraland login message")

    def login(self, url):
        login_id = request_id(url)
        callbacks = []
        posts = []
        self.page.on("response", lambda response: posts.append(response.status)
                     if response.request.method == "POST" and urlsplit(response.url).netloc == "dcl.dev"
                     and urlsplit(response.url).path == "/auth-api/identities" else None)
        cdp = self.context.new_cdp_session(self.page)
        cdp.send("Page.enable")
        cdp.on("Page.frameRequestedNavigation", lambda entry: callbacks.append(entry["url"])
               if entry.get("url", "").startswith("decentraland://") else None)
        try:
            self.page.goto(url, wait_until="domcontentloaded", timeout=35000)
            confirm = self.page.get_by_role("button", name="Continue", exact=True)
            confirm.wait_for(timeout=25000)
            self.page.wait_for_timeout(900)
            confirm.click()
            self.page.get_by_role("heading", name="Sign-in successful").wait_for(timeout=20000)
            self.login_allowed = False
            self.key = None
            self.page.screenshot(path=OUTPUT / "login-browser-success.png")
            self.page.get_by_role("button", name="Return to Decentraland").click()
            for _ in range(32):
                self.page.wait_for_timeout(250)
                anchors = self.page.locator("a[href^='decentraland:']").all()
                candidates = [anchor.get_attribute("href") for anchor in anchors] + callbacks
                callback = next((link for link in candidates if link and "signin=" in link), None)
                if callback is not None:
                    params = parse_qs(urlsplit(callback).query, keep_blank_values=True)
                    assert params.get("authRequestId") == [login_id] and params.get("signin")
                    assert "bridgeOnly" in params and posts == [201]
                    self.facts["login_identity_http"] = posts[0]
                    return callback
            raise RuntimeError("The login browser supplied no matching native callback")
        except BrowserTimeout:
            self.page.screenshot(path=OUTPUT / "login-browser-blocker.png")
            raise RuntimeError("Live browser login did not reach the expected control") from None
        finally:
            self.login_allowed = False
            self.key = None
            self.request_file.unlink(missing_ok=True)

    def cancel(self, kind):
        assert kind in {"tip", "gift", "credits", "purchase"}
        result = {"browser": "no live confirmation URL was generated"}
        self.facts["transaction_browser"][kind] = result
        for _ in range(45):
            if self.request_file.is_file():
                url = self.request_file.read_text(encoding="utf-8-sig").strip()
                if url:
                    self.request_file.unlink()
                    break
            time.sleep(0.5)
        else:
            return result
        request_id(url)
        result["browser"] = "opened the exact live auth URL generated by Unity"
        endings = {
            "tip": re.compile(r"tip cancel", re.I),
            "gift": re.compile(r"gift cancel", re.I),
            "credits": re.compile(r"purchase cancel", re.I),
            "purchase": re.compile(r"purchase cancel", re.I),
        }
        cancel = self.page.get_by_role("button", name=re.compile(r"^(Cancel|Deny)$"))
        try:
            self.page.goto(url, wait_until="domcontentloaded", timeout=35000)
            cancel.wait_for(timeout=35000)
        except BrowserTimeout:
            self.page.screenshot(path=OUTPUT / f"{kind}-browser-blocker.png", full_page=True)
            result["cancel"] = "no cancel control was present"
            return result
        result["confirmation"] = f"{kind}-browser-confirmation.png"
        details = self.page.get_by_text("Technical details", exact=True)
        if details.count() == 1:
            details.click(timeout=2000)
        self.page.screenshot(path=OUTPUT / result["confirmation"], full_page=True)
        cancel.click()
        result["cancel"] = "clicked the live browser cancel control"
        try:
            terminal = self.page.get_by_role("heading", name=endings[kind])
            generic_denial = re.compile(r"^Request (denied|declined|rejected)$", re.I)
            terminal.or_(self.page.get_by_role("heading", name=generic_denial)).first.wait_for(timeout=25000)
        except BrowserTimeout:
            result["terminal"] = "could not locate the expected cancellation heading"
        else:
            headings = self.page.get_by_role("heading").all_text_contents()
            result["terminal"] = next((heading for heading in headings if endings[kind].search(heading)
                                       or generic_denial.search(heading)), "unknown")
        result["browser_after_cancel"] = f"{kind}-browser-after-cancel.png"
        self.page.screenshot(path=OUTPUT / result["browser_after_cancel"], full_page=True)
        return result


def return_login(callback, session, bridge, events, facts):
    facts["login_callback"] = "Windows ShellExecute through registered Decentraland protocol"
    os.startfile(callback)
    if events.deleted.wait(15):
        facts["login_bridge_consumed"] = True
        return

    facts["native_bridge_file_created"] = events.created.is_set()
    facts["native_bridge_file_still_present"] = bridge.exists()
    current = elements(session)
    auth_open = any("authentication.mainscreen/" in row.get("path", "").lower() for row in current)
    if not auth_open or bridge.exists() or events.created.is_set():
        print("Continuing with the original Unity process after Windows protocol dispatch", flush=True)
        return

    screen(session, "login-unity-before-bridge-fixture")
    print("Windows protocol produced no bridge event while Unity waited. Applying the captured login callback to the hosted QA bridge.", flush=True)
    pending = bridge.with_suffix(".qa-tmp")
    pending.write_text(json.dumps({"deeplink": callback}), encoding="utf-8")
    pending.replace(bridge)
    facts["login_callback"] = "QA bridge fixture after Windows protocol dispatch did not create an observed bridge"
    facts["login_bridge_consumed"] = events.deleted.wait(12) and not bridge.exists()


def main():
    facts = {
        "gateway": GATEWAY, "unity_build": "28116 (7308da1)", "launcher": "1.24.3",
        "browser_capture": "Unity AltTester URL capture, read through an isolated Edge context",
        "blocked_wallet_operations": 0, "transaction_browser": {}, "flows": {},
    }
    player = None
    observer = None
    try:
        launcher = registered_launcher()
        facts["registered_handler"] = launcher.name
        request_file = Path.home() / "AppData/LocalLow/Decentraland/Explorer/auth-url.txt"
        launcher_directory = Path(os.environ["LOCALAPPDATA"]) / "DecentralandLauncherLight"
        bridge = launcher_directory / "deeplink-bridge.json"
        assert not request_file.exists() and not bridge.exists(), "Expected a clean Windows profile"
        launcher_directory.mkdir(exist_ok=True)
        bridge_events = BridgeEvents(bridge)
        observer = Observer()
        observer.schedule(bridge_events, str(launcher_directory), recursive=False)
        wallet_key = secrets.randbelow(2**255 - 1) + 1
        wallet_address = ethkeys.address_of(wallet_key)
        peer_key = secrets.randbelow(2**255 - 1) + 1
        try:
            facts["disposable_profiles"] = create_disposable_profiles(wallet_key, peer_key, seed_primary=True)
        except (OSError, RuntimeError) as error:
            facts["disposable_profiles"] = {"status": "fixture unavailable", "error": type(error).__name__}
        executable = TEMP / "unity/Decentraland.exe"
        arguments = ["-force-d3d11", "-force-driver-type-warp", "-screen-fullscreen", "0",
                     "-screen-width", "1280", "-screen-height", "720", "--resolution", "1280x720", "--windowed-mode",
                     "-logFile", str(UNITY_LOG), "--gateway", GATEWAY, "--position", "-98,-95",
                     "--skip-minimum-specs-screen", "--mcp-port", "8123", "--alttester"]
        facts["launch_destination"] = "Audio Hot Lab, Genesis City -98,-95"
        if os.environ.get("QA2830_NO_LIVEKIT") == "1":
            arguments.append("--no-livekit-mode")
            facts["multiplayer_override"] = "Unity --no-livekit-mode QA fallback; gateway and account APIs still live"
        player = subprocess.Popen([str(executable), *arguments], cwd=executable.parent)
        os.environ["QA2830_PLAYER_PID"] = str(player.pid)
        session = get_session(player)
        facts["original_unity_pid"] = player.pid
        assert explorer_pids(launcher) == [player.pid]
        observer.start()
        with sync_playwright() as service:
            edge = service.chromium.launch(channel="msedge", headless=True, args=["--disable-external-intent-requests"])
            context = edge.new_context(viewport={"width": 1440, "height": 900})
            browser = Browser(context, wallet_address, wallet_key, request_file, facts)
            try:
                login_url = native_request(session, player, request_file)
                screen(session, "login-unity-waiting")
                callback = browser.login(login_url)
                return_login(callback, session, bridge, bridge_events, facts)
                facts["player_ready"] = prepare_player(session, player, wallet_address, lambda name: screen(session, name))
                if not facts["player_ready"].get("startup_blocked"):
                    facts["flows"]["disposable_profiles"] = facts["disposable_profiles"]
                    facts["flows"] = exercise_flows(session, OUTPUT, facts["flows"], browser.cancel)
                facts["unity_pids_after"] = explorer_pids(launcher)
                assert facts["unity_pids_after"] == [player.pid], "Original Unity process did not survive"
            finally:
                context.close()
                edge.close()
    finally:
        if observer is not None and observer.is_alive():
            observer.stop()
            observer.join(timeout=5)
        if player is not None and player.poll() is None:
            player.terminate()
            player.wait(timeout=20)
        if UNITY_LOG.is_file():
            markers = ("successfully handled deeplink", "Livekit handshake timed out",
                       "Multiplayer services are offline", "[REALM]", "ProfileFetchFailedException",
                       "ProfileNotFoundException", "Failed to connect", "Unable to resolve host",
                       "DONATIONS", "CoinGecko", "response code: 404", "response code: 503")
            counts = {marker: 0 for marker in markers}
            donation_error_categories = set()
            with UNITY_LOG.open(encoding="utf-8", errors="replace") as log:
                for line in log:
                    lower_line = line.lower()
                    for marker in markers:
                        if marker.lower() in lower_line:
                            counts[marker] += 1
                    if "donation" in lower_line:
                        donation_error_categories.update(re.findall(
                            r"\b[A-Z][A-Za-z]+Exception\b|\b(?:HTTP|status|response code)[: /]+[45][0-9]{2}\b",
                            line,
                        ))
            facts["sanitized_log_marker_counts"] = counts
            facts["donation_error_categories"] = sorted(donation_error_categories)
        (OUTPUT / "live-results.json").write_text(json.dumps(facts, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
