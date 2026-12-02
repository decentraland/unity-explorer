"""Capture player-visible live dcl.dev entry points, stopping at browser cancellation."""

import base64
import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import re
import subprocess
import time

from rpc_base import rpc, tool


TIP_PLACE = "Audio Hot Lab"
TIP_PARCEL = (-98, -95)
TIP_PANEL = r"/(?:donationspanel|donationcontainer)(?:/|$)"
TIP_SEND = TIP_PANEL + r".*/send$"
PASSPORT = r"/passport(?:/|$)"
GIFT_POPUP = r"/selectiongiftpopup\b"
CREDITS_POPUP = r"/creditpurchasepopup\b"
CLOSE = r".*?/(?:closebutton|background_close|cancelbutton)$"
CREATIONS_CARD = (
    "Passport/BackgroundContainer/Scroll View/Viewport/CreationsSectionPanel/"
    "CreationsDetails_PassportSubView/Sections/CreatedWearablesContainer/EquippedItem_PassportField"
)

# MCP exposes controls, so read noninteractive labels and blockers from the captured PNG.
OCR = r"""
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null=[Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
$null=[Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
$null=[Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
$asTask=[System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and
    $_.GetParameters()[0].ParameterType.Name.Split([char]96)[0] -eq 'IAsyncOperation'
} | Select-Object -First 1
function Complete($op,$type) {
    $task=$asTask.MakeGenericMethod($type).Invoke($null,@($op))
    $task.Wait()
    $task.Result
}
$file=Complete ([Windows.Storage.StorageFile]::GetFileFromPathAsync($env:QA2830_OCR_IMAGE)) ([Windows.Storage.StorageFile])
$stream=Complete ($file.OpenReadAsync()) ([Windows.Storage.Streams.IRandomAccessStreamWithContentType])
$decoder=Complete ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
$bitmap=Complete ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$engine=[Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
$result=Complete ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
ConvertTo-Json -InputObject @($result.Lines | ForEach-Object Text) -Compress
"""


def path_of(row):
    path = re.sub(r"\[\d+\]|\(Clone\)", "", row.get("path", ""), flags=re.I)
    return "/" + path.strip("/").lower()


def read_screen(path):
    env = {**os.environ, "QA2830_OCR_IMAGE": str(path.resolve())}
    result = subprocess.run(
        ["powershell.exe", "-NonInteractive", "-NoProfile", "-Command", OCR],
        env=env, capture_output=True, timeout=16, check=True,
    )
    return json.loads(result.stdout.decode(errors="replace"))


class Player:
    def __init__(self, session, output_dir, report=None, browser_cancel=None):
        self.session = session
        self.output = Path(output_dir)
        self.output.mkdir(parents=True, exist_ok=True)
        self.log = report if callable(report) else lambda message: print(message, flush=True)
        self.evidence = report if isinstance(report, dict) else {}
        self.screens = self.evidence.setdefault("screens", [])
        self.actions = self.evidence.setdefault("actions", [])
        self.flows = self.evidence.setdefault("flows", {})
        self.browser_cancel = browser_cancel
        self.dismissed_performance_prompt = False

    def flush(self):
        target = self.output / "unity-player-observations.json"
        target.write_text(json.dumps(self.evidence, indent=2), encoding="utf-8")

    def controls(self):
        options = {"stack": "ugui", "checkOcclusion": True}
        for _ in range(3):
            result = tool(self.session, "ui_list", options)
            rows = [row for row in result.get("elements", []) if not row.get("occluded")]
            close = next((row for row in rows if path_of(row).endswith("/performanceissueprompt/panel/buttonsrow/buttonsrow/closebutton")), None)
            if not close:
                return rows
            if not self.dismissed_performance_prompt:
                toggle = next((row for row in rows if path_of(row).endswith("/performanceissueprompt/panel/dontshowthisagaintoggle")), None)
                if toggle:
                    self.click_row(toggle)
                self.dismissed_performance_prompt = True
            self.click_row(close)
            time.sleep(.65)
        return rows

    def find(self, pattern, *, label=None, timeout=2):
        deadline = time.monotonic() + timeout
        while True:
            for row in self.controls():
                if re.search(pattern, path_of(row)) and (
                    label is None or re.search(label, row.get("label") or "", re.I)
                ):
                    return row
            if time.monotonic() >= deadline:
                return None
            time.sleep(.35)

    def action(self, name, args):
        try:
            response = tool(self.session, name, args)
        except (OSError, RuntimeError, ValueError) as error:
            response = {"ok": False, "error": str(error)}
        self.actions.append({"tool": name, "input": args, "response": response})
        self.flush()
        return response.get("ok") is not False

    def click(self, pattern, *, label=None, timeout=2):
        row = self.find(pattern, label=label, timeout=timeout)
        if not row:
            return False
        return self.click_row(row)

    def click_row(self, row):
        return self.action("ui_click", {"path": row["path"]})

    def snap(self, name, *, read=True):
        file = self.output / (name + ".png")
        screen = {"name": name}
        self.screens.append(screen)
        try:
            self.controls()
        except (OSError, RuntimeError, ValueError):
            pass
        try:
            result, _ = rpc("tools/call", {
                "name": "screenshot", "arguments": {"maxWidth": 1280, "quality": "png"},
            }, self.session)
            content = next(item for item in result["content"] if item["type"] == "image")
            file.write_bytes(base64.b64decode(content["data"], validate=True))
            screen["file"] = file.name
        except (OSError, RuntimeError, ValueError, StopIteration, KeyError) as error:
            screen["screenshot_error"] = str(error)
        if read and "file" in screen:
            try:
                screen["screen_text_ocr"] = read_screen(file)
            except (OSError, ValueError, subprocess.SubprocessError) as error:
                screen["ocr_error"] = str(error)
        try:
            screen["visible_controls"] = [
                {"path": row.get("path"), "label": row.get("label"), "kind": row.get("kind")}
                for row in self.controls()
            ]
        except (OSError, RuntimeError, ValueError) as error:
            screen["controls_error"] = str(error)
        self.flush()
        self.log(f"#2830 Unity evidence {name}: {screen.get('file', 'screenshot unavailable')}")
        return " ".join(screen.get("screen_text_ocr", [])).casefold()

    def outcome(self, flow, status, detail, **facts):
        self.flows[flow] = {"status": status, "detail": detail, **facts}
        self.flush()
        self.log(f"#2830 {flow} {status}: {detail}")

    def handoff(self, kind, button):
        if self.browser_cancel is None:
            self.outcome(kind, "blocked", "Browser cancellation callback is unavailable")
            return
        if not self.click(button):
            self.snap(f"{kind}-action-unavailable")
            self.outcome(kind, "blocked", "The final Unity entry control was not enabled")
            return
        time.sleep(1)
        self.snap(f"{kind}-unity-waiting-for-browser", read=False)
        # Only the outer harness may touch the browser, and only to decline.
        try:
            browser = self.browser_cancel(kind)
        except Exception as error:
            self.snap(f"{kind}-unity-browser-handoff-error")
            self.outcome(kind, "unverified", f"Browser callback failed: {error}")
            return
        time.sleep(3)
        self.snap(f"{kind}-unity-after-browser")
        self.outcome(kind, "attempted", "Unity entry action and browser callback attempted", browser=browser)


def open_map_place(player):
    player.click(r"/(?:upperlayout/mapbutton|minimap/.*/minimaprendererbutton)$")
    search = player.find(r"/navmap/placesandeventspanel/searchbarcontainer/searchbar$", timeout=6)
    if not search:
        return
    player.action("ui_set_text", {"path": search["path"], "text": TIP_PLACE, "submit": True})
    if not player.click(r"/searchplaces/.*/placesearchentry(?:/.*)?$", label=TIP_PLACE, timeout=8):
        player.click(r"/searchplaces/.*/placesearchentry(?:/.*)?$", timeout=2)


def run_tip(player):
    player.snap("tip-unity-minimap-before", read=False)
    donate = r"/minimap/.*/donatebutton$"
    if not player.click(donate, timeout=3):
        result, _ = rpc("tools/call", {
            "name": "teleport", "arguments": {"x": TIP_PARCEL[0], "y": TIP_PARCEL[1], "waitForReady": False},
        }, player.session)
        player.actions.append({"action": f"/goto {TIP_PARCEL[0]},{TIP_PARCEL[1]}", "result": result.get("content")})
        player.click(donate, timeout=26)
    amount_input = TIP_PANEL + r".*/donationinputmana$"
    amount = player.find(amount_input, timeout=8)
    if not amount and player.click(donate, timeout=2):
        player.snap("tip-unity-after-minimap-retry", read=False)
        amount = player.find(amount_input, timeout=8)
    if not amount:
        open_map_place(player)
        player.snap("tip-unity-place-info")
        player.click(r"/placesandeventspanel/.*/donations?button$", timeout=5)
        amount = player.find(amount_input, timeout=8)
    preset = player.find(TIP_PANEL + r".*/suggestion4$", timeout=7)
    if preset:
        player.click_row(preset)
        amount = player.find(TIP_PANEL + r".*/donationinputmana$", timeout=5)
    amount_set = bool(amount and player.action("ui_set_text", {"path": amount["path"], "text": "1"}))
    text = player.snap("tip-unity-starting-screen")
    if "insufficient mana" in text:
        player.outcome("tip", "blocked", "Insufficient MANA", missing_fixture="At least 1 Polygon MANA in the disposable sender account")
    elif not player.find(TIP_SEND, timeout=4):
        player.outcome("tip", "blocked", "No enabled Send Tip control in the resulting Unity screen", missing_fixture="A visible creator tip entry and sufficient Polygon MANA")
    elif not amount_set:
        player.outcome("tip", "blocked", "Unable to set the 1 MANA QA amount using the client control")
    else:
        player.handoff("tip", TIP_SEND)
    player.click(r"/(?:donationerrordialog|donationspanel|navmap)" + CLOSE, timeout=1)


def peer_name(player):
    seeded = player.evidence.get("disposable_profiles", {})
    return os.getenv("QA2830_DISPOSABLE_PEER", "").strip() or seeded.get("peer_name", "")


def open_peer_passport(player):
    player.click(r"/(?:sidebarview/bottomlayout/friendsbutton|sidebarfriendsbutton)(?:/button)?$")
    player.click(r"/friendspanel/.*/tabs/friendsbutton$", timeout=3)
    peer = peer_name(player)
    if not peer:
        player.snap("passport-unity-friend-list")
        return False
    pattern = r"/friendlistuser(?: variant)?$"
    row = player.find(pattern, label=re.escape(peer), timeout=7)
    fixture = player.evidence.get("disposable_profiles", {})
    if not row and fixture.get("friends_contains_peer"):
        rows = [control for control in player.controls() if re.search(pattern, path_of(control))]
        if len(rows) == 1:
            row = rows[0]
    if row and player.click_row(row):
        if player.find(PASSPORT + r".*overviewsectionbutton$", timeout=9):
            return True
    player.snap("passport-unity-friend-list")
    return False


def open_public_passport(player):
    player.click(r"/passport\b" + CLOSE, timeout=2)
    player.click(r"/friendspanel" + CLOSE, timeout=1)
    player.click(r"/upperlayout/discoverbutton$", timeout=3)
    player.click(r"/discovermenu/(?:.*/)?places(?:/button)?$", timeout=5)
    search = player.find(r"/placessection/places/header/filters/searchbar$", timeout=6)
    if not search:
        return False
    player.action("ui_set_text", {"path": search["path"], "text": "Old McTiger", "submit": True})
    if not player.click(r"/placesresults/.*/placecard$", label="Old McTiger", timeout=12):
        player.snap("passport-unity-place-search-blocker")
        return False
    player.snap("passport-unity-public-place", read=False)
    player.click(r"/(?:placedetailpanel|placedetails|detailpanel)/.*/creatorthumbnail$", timeout=5)
    return bool(player.find(r"/passport/(?:.*overviewsectionbutton|background_close)$", timeout=20))


def run_gift(player):
    player.click(PASSPORT + r".*/contextmenubutton$", timeout=5)
    player.snap("gift-unity-passport-menu")
    if not player.click(r"/(?:genericcontextmenu|contextmenu)(?:[^/]*)/.*", label=r"^\s*gift\s*$", timeout=4):
        player.outcome("gift", "blocked", "Gift action is unavailable in the Passport menu", missing_fixture="An eligible other Passport with gifting enabled")
        player.click(r"^/popupcloser/button$", timeout=.5)
        return
    player.click(GIFT_POPUP + r".*/togglewearables$", timeout=3)
    item_control = GIFT_POPUP + r".*/giftingitem(?:/.*)?$"
    time.sleep(5)
    text = player.snap("gift-unity-starting-screen")
    item = os.getenv("QA2830_DISPOSABLE_GIFTABLE", "").strip()
    peer = peer_name(player)
    if "no assets match your search terms" in text:
        player.outcome("gift", "blocked", "No assets match your search terms.", missing_fixture="An unequipped, owned, transferable wearable in the disposable sender's inventory")
    elif not item or not peer or peer.casefold() not in text:
        player.outcome("gift", "blocked", "The wearable and recipient for a disposable gift could not both be identified", missing_fixture="Set QA2830_DISPOSABLE_PEER and QA2830_DISPOSABLE_GIFTABLE to the exact visible fixture names")
    elif player.click(item_control, label=r"^\s*" + re.escape(item) + r"\s*$"):
        player.snap("gift-unity-selected-wearable")
        player.handoff("gift", GIFT_POPUP + r".*/sendgiftbutton$")
    else:
        player.outcome("gift", "blocked", "Configured wearable could not be addressed by the Unity UI driver")
    player.click(GIFT_POPUP + r"/(?:background_close|.*/cancel(?:button)?)$", timeout=2)


def open_creations_buy(player):
    for index in range(10):
        card = CREATIONS_CARD + (f"[{index}]" if index else "")
        try:
            hover = tool(player.session, "ui_hover", {"path": card})
        except (OSError, RuntimeError, ValueError):
            continue
        if hover.get("ok") is False:
            continue
        time.sleep(0.2)
        path = card + "/Container/FullEquippedItemItem/HoverBackground/Buttons/Buy"
        row = next((element for element in player.controls() if element["path"].casefold() == path.casefold()), None)
        if row is not None:
            player.snap("credits-unity-listing-buy-control", read=False)
            if player.click_row(row):
                return True
    return False


def point_in_player(x, y, *, click=False):
    pid = int(os.environ["QA2830_PLAYER_PID"])
    user32 = ctypes.windll.user32
    user32.GetForegroundWindow.restype = wintypes.HWND
    handles = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def collect(handle, _):
        process = wintypes.DWORD()
        user32.GetWindowThreadProcessId(handle, ctypes.byref(process))
        if process.value == pid and user32.IsWindowVisible(handle):
            handles.append(handle)
        return True

    user32.EnumWindows(collect, 0)
    if len(handles) != 1 or not (0 < x < 1 and 0 < y < 1):
        return False
    handle = handles[0]
    rect = wintypes.RECT()
    if not user32.GetClientRect(handle, ctypes.byref(rect)):
        return False
    point = wintypes.POINT(round(rect.right * x), round(rect.bottom * y))
    if not user32.ClientToScreen(handle, ctypes.byref(point)):
        return False
    user32.SetForegroundWindow(handle)
    if user32.GetForegroundWindow() != handle or not user32.SetCursorPos(point.x, point.y):
        return False
    if click:
        time.sleep(0.15)
        user32.mouse_event(2, 0, 0, 0, 0)
        user32.mouse_event(4, 0, 0, 0, 0)
    return True


def open_creations_buy_with_pointer(player):
    # These are the first three visible card centers in the captured 768x576 Creations layout.
    for x in (0.398, 0.488, 0.58):
        if not point_in_player(x, 0.411):
            return False
        time.sleep(0.65)
        result = tool(player.session, "ui_list", {"stack": "ugui", "checkOcclusion": False})
        row = next((entry for entry in result["elements"]
                    if re.search(PASSPORT + r".*/createdwearablescontainer/.*/hoverbackground/.*/buy$", path_of(entry))), None)
        if row:
            player.snap("credits-unity-listing-buy-control", read=False)
            center = row["center"]
            clicked = point_in_player(center["x"], center["y"], click=True)
            player.actions.append({"tool": "Windows pointer", "input": {"path": row["path"]}, "response": {"ok": clicked}})
            return clicked
    return False


def run_credits(player):
    player.click(PASSPORT + r".*overviewsectionbutton$", timeout=1)
    buy = PASSPORT + r".*/equippeditems?[^/]*.*/buy$"
    card = player.find(buy, timeout=7)
    if not card:
        creations = PASSPORT + r".*creationssectionbutton$"
        if not player.click(creations, timeout=12):
            raw = tool(player.session, "ui_list", {"stack": "ugui", "checkOcclusion": False})
            tab = next((entry for entry in raw["elements"] if re.search(creations, path_of(entry))), None)
            if tab:
                point_in_player(tab["center"]["x"], tab["center"]["y"], click=True)
        player.snap("credits-unity-creations", read=False)
        card = player.find(PASSPORT + r".*/createdwearablescontainer/.*/buy$", timeout=9)
    if not card and not open_creations_buy(player) and not open_creations_buy_with_pointer(player):
        text = player.snap("credits-unity-passport-listings")
        detail = "There are no creations to show yet" if "there are no creations to show yet" in text else "No listed wearable with an enabled Buy control appeared in Passport"
        player.outcome("credits", "blocked", detail, missing_fixture="A Passport with an eligible listed wearable and credits purchase access")
        return False
    if card:
        player.snap("credits-unity-passport-listed-wearable")
        player.click_row(card)
    player.find(CREDITS_POPUP, timeout=14)
    text = player.snap("credits-unity-starting-screen")
    if "your balance is a little short" in text or "you will need to buy" in text:
        player.outcome("credits", "blocked", "Your balance is a little short", missing_fixture="Spendable test credits covering this wearable")
    elif not player.find(CREDITS_POPUP + r".*/confirmbutton$", timeout=3):
        player.outcome("credits", "blocked", "No enabled in-client credit purchase confirmation appeared", missing_fixture="An active credits-priced listing and eligible buyer with sufficient credits")
    else:
        listing = os.getenv("QA2830_DISPOSABLE_LISTING", "").strip()
        if listing and listing.casefold() in text:
            player.handoff("credits", CREDITS_POPUP + r".*/confirmbutton$")
        else:
            player.outcome("credits", "blocked", "The displayed listing was not identified as the configured disposable QA listing", missing_fixture="Set QA2830_DISPOSABLE_LISTING to its visible item name")
    player.click(CREDITS_POPUP + CLOSE, timeout=1)
    return True


def run_passport(player):
    player.snap("passport-unity-entry", read=False)
    using_peer = open_peer_passport(player)
    if not using_peer and not open_public_passport(player):
        player.snap("passport-unity-unavailable")
        for flow in ("gift", "credits"):
            player.outcome(flow, "blocked", "Unable to open another player's Passport", missing_fixture="A reachable other player with a published profile or a disposable peer in the friend's list")
        return
    player.snap("passport-unity-other-player")
    run_gift(player)
    if not run_credits(player) and using_peer and open_public_passport(player):
        player.snap("credits-unity-public-creator-passport")
        run_credits(player)


def exercise_tip(session, output_dir, report=None, browser_cancel=None):
    player = Player(session, output_dir, report, browser_cancel)
    run_tip(player)
    return player.evidence


def exercise_passport(session, output_dir, report=None, browser_cancel=None):
    player = Player(session, output_dir, report, browser_cancel)
    run_passport(player)
    return player.evidence


def exercise_flows(session, output_dir, report=None, browser_cancel=None):
    """Use a disposable browser-wallet login that requires browser review for spending."""
    player = Player(session, output_dir, report, browser_cancel)
    configured_flow = os.getenv("QA2830_FLOW", "")

    def public_credits(player):
        player.snap("credits-unity-before-discover", read=False)
        if not open_public_passport(player):
            player.snap("credits-unity-public-passport-blocker")
            player.outcome("credits", "unverified", "The driver did not reach the public creator Passport")
            return
        player.snap("credits-unity-public-creator-passport")
        run_credits(player)

    all_flows = (("tip", run_tip), ("passport", run_passport))
    selected = {"tip": (("tip", run_tip),), "credits": (("credits", public_credits),)}
    for kind, exercise in selected.get(configured_flow, all_flows):
        try:
            exercise(player)
        except (OSError, RuntimeError, ValueError) as error:
            player.snap(f"{kind}-unity-harness-error")
            for flow in ("gift", "credits") if kind == "passport" else (kind,):
                if flow not in player.flows:
                    player.outcome(flow, "unverified", f"Unity navigation failed: {error}")
    return player.evidence
