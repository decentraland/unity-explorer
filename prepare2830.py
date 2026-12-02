"""Prepare a short-lived Windows Explorer QA session on live dcl.dev."""

import base64
import hashlib
import json
import time
import uuid
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen

import ethkeys
from rpc_base import tool


ORIGIN = "https://dcl.dev"


def _find(elements, path_part, kind=None):
    return next(
        (
            element for element in elements
            if path_part.casefold() in element.get("path", "").casefold()
            and (kind is None or element.get("kind") == kind)
            and element.get("interactable", True)
        ),
        None,
    )


def _click(session, element):
    return tool(session, "ui_click", {"path": element["path"]}).get("ok", True)


def prepare_player(session, player, wallet_address, capture):
    """Advance the normal onboarding controls and wait for this wallet's HUD."""
    expected_wallet = wallet_address.lower()
    deadline = time.monotonic() + 230
    ready_since = None
    saved = set()
    clicked = set()
    retry_closed = False

    def save(name):
        if name not in saved:
            capture(name)
            saved.add(name)

    while time.monotonic() < deadline:
        if player.poll() is not None:
            raise RuntimeError("The original Unity player exited during onboarding")
        try:
            elements = tool(session, "ui_list", {"stack": "ugui"})["elements"]
            paths = [element["path"].casefold() for element in elements]
            recovery = _find(elements, "ErrorPopupWithRetry/RestrictedUserPopup/Container/Content/RestartApplication", "button")
            if recovery and recovery.get("label", "").casefold() == "continue":
                if retry_closed:
                    save("unity-startup-blocker-after-continue")
                    return {"pid": player.pid, "startup_blocked": True, "continue_retried": True}
                save("unity-startup-blocker")
                if "retry" not in clicked and _click(session, recovery):
                    clicked.add("retry")
                time.sleep(1.25)
                continue
            if "retry" in clicked:
                retry_closed = True
            close = _find(elements, "AltTesterPrefab/AltDialog/Dialog/CloseButton", "button")
            if close is None:
                close = _find(elements, "PerformanceIssuePrompt/Panel/ButtonsRow/ButtonsRow/CloseButton", "button")
            if close and _click(session, close):
                time.sleep(1)
                continue

            avatar_continue = next(
                (element for element in elements if "selectavatar" in element["path"].casefold()
                 and "continuebutton" in element["path"].casefold()
                 and element.get("kind") == "button" and element.get("interactable", True)),
                None,
            )
            terms = _find(elements, "TermsOfUse.Toggle")
            jump = _find(elements, "JumpIn", "button")
            if avatar_continue:
                save("onboarding-choose-a-starting-look")
                if "avatar" not in clicked and _click(session, avatar_continue):
                    clicked.add("avatar")
            elif terms or any("termsofuse.toggle" in path for path in paths):
                save("onboarding-create-profile")
                field = _find(elements, "TextInput.Name", "inputField")
                if field and "name" not in clicked:
                    name = "QA2830" + expected_wallet[-8:]
                    result = tool(session, "ui_set_text", {"path": field["path"], "text": name, "submit": True})
                    if result.get("ok", True):
                        clicked.add("name")
                if terms and "name" in clicked and "terms" not in clicked and _click(session, terms):
                    clicked.add("terms")
                    time.sleep(1)
                    continue
                if jump and "terms" in clicked and "create" not in clicked:
                    save("onboarding-ready-to-jump-in")
                    if _click(session, jump):
                        clicked.add("create")
            elif jump and any("lobby" in path and "jumpin" in path for path in paths):
                save("onboarding-existing-account-lobby")
                if "join" not in clicked and _click(session, jump):
                    clicked.add("join")
            else:
                state = tool(session, "get_player_state", {})
                scene_state = tool(session, "get_scene_state", {})
                scene = scene_state.get("scene") or {}
                right_wallet = (state.get("address") or "").lower() == expected_wallet
                hud_visible = any(
                    "/sidebarview/bottomlayout/friendsbutton" in path
                    or "/sidebarprofilebutton/openprofilebutton" in path
                    for path in paths
                )
                auth_visible = any("/authentication.mainscreen/" in path for path in paths)
                if right_wallet and hud_visible and not auth_visible and scene_state.get("loadingScreenOn") is False:
                    if ready_since is None:
                        ready_since = time.monotonic()
                    elapsed = time.monotonic() - ready_since
                    if (scene.get("isReady") and elapsed >= 2) or elapsed >= 28:
                        save("unity-signed-in-world" if scene.get("isReady") else "unity-signed-in-hud")
                        return {
                            "pid": player.pid,
                            "scene_ready": bool(scene.get("isReady")),
                            "parcel": scene_state.get("currentParcel") or state.get("parcel"),
                            "scene": scene.get("name"),
                            "profile_created_in_unity": "create" in clicked,
                        }
                else:
                    ready_since = None
        except (OSError, RuntimeError):
            pass
        time.sleep(1.25)

    save("onboarding-world-timeout")
    raise RuntimeError("Unity did not reach the disposable wallet's signed-in HUD")


def _http(path, *, method="GET", data=None, headers=None, timeout=16):
    request = Request(
        ORIGIN + path,
        method=method,
        data=data,
        headers={"User-Agent": "UnityExplorerQA/2830", "Accept": "application/json", **(headers or {})},
    )
    try:
        with urlopen(request, timeout=timeout) as response:
            body = response.read(2 * 1024 * 1024)
            try:
                return response.status, json.loads(body)
            except ValueError:
                return response.status, {}
    except HTTPError as error:
        return error.code, {}
    except (URLError, OSError):
        return 0, {}


def _signed_link(key, payload):
    return {
        "type": "ECDSA_SIGNED_ENTITY",
        "payload": payload,
        "signature": ethkeys.personal_sign(key, payload),
    }


def _signer_link(address):
    return {"type": "SIGNER", "payload": address, "signature": ""}


def _multipart(fields, entity_id, entity):
    boundary = "UnityQa2830" + uuid.uuid4().hex
    parts = [
        (f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"\r\n\r\n{value}\r\n').encode()
        for name, value in fields.items()
    ]
    parts.extend((
        (f'--{boundary}\r\nContent-Disposition: form-data; name="{entity_id}"; filename="{entity_id}"\r\n'
         "Content-Type: application/octet-stream\r\n\r\n").encode(),
        entity,
        f"\r\n--{boundary}--\r\n".encode(),
    ))
    return b"".join(parts), f"multipart/form-data; boundary={boundary}"


def _deploy_profile(key, address, name):
    prefix = "urn:decentraland:off-chain:base-avatars:"
    wearables = ("f_sweater", "f_jeans", "bun_shoes", "two_tails", "f_eyes_01", "f_eyebrows_00", "f_mouth_00")

    def color(red, green, blue):
        return {"color": {"r": red, "g": green, "b": blue, "a": 1}}

    avatar = {
        "bodyShape": prefix + "BaseFemale",
        "wearables": [prefix + wearable for wearable in wearables],
        "emotes": [{"slot": i, "urn": urn} for i, urn in enumerate(("wave", "clap", "dance"))],
        "eyes": color(.2, .35, .55),
        "skin": color(.6, .45, .35),
        "hair": color(.8, .28, .12),
    }
    profile = {
        "name": name, "userId": address, "ethAddress": address, "version": 1,
        "hasClaimedName": False, "hasConnectedWeb3": True, "description": "Temporary Unity QA profile.",
        "tutorialStep": 256, "avatar": avatar,
    }
    descriptor = {
        "version": "v3", "type": "profile", "pointers": [address],
        "timestamp": time.time_ns() // 1_000_000, "metadata": {"avatars": [profile]},
    }
    entity = json.dumps(descriptor, separators=(",", ":")).encode()
    content_hash = bytes.fromhex("01551220") + hashlib.sha256(entity).digest()
    entity_id = "b" + base64.b32encode(content_hash).decode().lower().rstrip("=")
    fields = {"entityId": entity_id}
    for i, link in enumerate((_signer_link(address), _signed_link(key, entity_id))):
        fields.update({f"authChain[{i}][{name}]": value for name, value in link.items()})

    data, content_type = _multipart(fields, entity_id, entity)
    for _ in range(3):
        status, _ = _http(
            "/content/entities", method="POST", data=data,
            headers={"Content-Type": content_type}, timeout=35,
        )
        if status not in (0, 429, 503):
            break
        time.sleep(2)

    if status not in (0, 409) and not 200 <= status < 300:
        return {"deploy_http": status, "visible": False}
    for _ in range(10):
        _, response = _http(f"/lambdas/profiles/{address}")
        profiles = response.get("avatars", []) if isinstance(response, dict) else []
        if any(profile.get("name") == name for profile in profiles):
            return {"deploy_http": status, "visible": True}
        time.sleep(2)
    return {"deploy_http": status, "visible": False}


def _social(method, path, key, address, data=None):
    timestamp = str(time.time_ns() // 1_000_000)
    payload = f"{method}:{path}:{timestamp}:{{}}".lower()
    return _http(
        path, method=method, data=json.dumps(data).encode() if data is not None else None,
        headers={
            "Content-Type": "application/json",
            "x-identity-timestamp": timestamp,
            "x-identity-metadata": "{}",
            "x-identity-auth-chain-0": json.dumps(_signer_link(address)),
            "x-identity-auth-chain-1": json.dumps(_signed_link(key, payload)),
        },
    )


def create_disposable_profiles(key, peer_key, *, seed_primary=False):
    """Use only the two caller-generated disposable wallets for the peer setup."""
    address, peer_address = (ethkeys.address_of(private).lower() for private in (key, peer_key))
    if address == peer_address:
        raise ValueError("The QA player and peer need distinct disposable wallets")

    peer_name = "QAPeer" + peer_address[-8:]
    result = {
        "peer_address": peer_address,
        "peer_name": peer_name,
        "peer_profile": _deploy_profile(peer_key, peer_address, peer_name),
        "friends_contains_peer": False,
    }
    if seed_primary:
        result["primary_profile"] = _deploy_profile(key, address, "QA2830" + address[-8:])
    if not result["peer_profile"]["visible"]:
        return result

    path = "/social-api/v1/friendship-requests"
    request_status, _ = _social("POST", path, peer_key, peer_address, {"address": address})
    result["friend_request_http"] = request_status
    accept_status, _ = _social("PATCH", f"{path}/{peer_address}", key, address, {"intention": "accepted"})
    result["friend_accept_http"] = accept_status
    read_status, response = _social("GET", "/social-api/v2/friends", key, address)
    result["friends_read_http"] = read_status
    rows = response.get("data", {}).get("results", [])
    result["friends_contains_peer"] = any((row.get("address") or "").lower() == peer_address for row in rows)
    return result
