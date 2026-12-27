"""Exercise only the disposable loopback CI service and its PostgreSQL database."""
import base64
import concurrent.futures
import hashlib
import hmac
import json
import os
import sys
import time
import urllib.error
import urllib.request


def encode(value):
    return base64.urlsafe_b64encode(value).decode().rstrip("=")


def token(subject, role=None, extra_claims=None):
    header = encode(b'{"alg":"HS256","typ":"JWT"}')
    claims = dict(role=role or ("admin" if subject == "admin" else "user"),
                  exp=int(time.time()) + 180, iss="reserva-salas", aud="reserva-salas")
    if subject is not None:
        claims["sub"] = subject
    claims.update(extra_claims or {})
    payload = header + "." + encode(json.dumps(claims).encode())
    signature = hmac.new(os.environ["Jwt__Key"].encode(), payload.encode(), hashlib.sha256)
    return payload + "." + encode(signature.digest())


def call(method, path, actor=None, data=None, bearer=None):
    headers = {"Content-Type": "application/json"}
    if bearer is not None or actor:
        headers["Authorization"] = "Bearer " + (bearer or token(actor))
    request = urllib.request.Request("http://127.0.0.1:5098/api/" + path,
                                     json.dumps(data).encode() if data else None,
                                     headers, method=method)
    try:
        with urllib.request.urlopen(request, timeout=15) as response:
            return response.status, json.loads(response.read() or b"null")
    except urllib.error.HTTPError as error:
        return error.code, None


# A deliberately invalid room payload exercises authentication and authorization
# without accessing PostgreSQL or modifying state.
def check_audience():
    invalid_room = dict(name="", capacity=0)
    for audience in ("reserva-salas/", "Reserva-Salas", "other", ["other", "reserva-salas/"]):
        status, _ = call("POST", "rooms", data=invalid_room,
                         bearer=token("admin", extra_claims={"aud": audience}))
        assert status == 401, (audience, status)
    for audience in ("reserva-salas", ["other", "reserva-salas"]):
        status, _ = call("POST", "rooms", data=invalid_room,
                         bearer=token("admin", extra_claims={"aud": audience}))
        assert status == 400, (audience, status)
    print("OK: exact JWT audience (including arrays)")


check_audience()
if sys.argv[1:] == ["--auth-only"]:
    sys.exit(0)

room = dict(name="Sala A", capacity=4)
assert call("GET", "rooms")[0] == 401
assert call("POST", "rooms", "ana", room)[0] == 403
# A valid signature and administrator role alone must not authorize an invalid actor.
for subject in (None, "", " ", "ana\x00", "a" * 201):
    invalid = token(subject, role="admin")
    assert call("GET", "rooms", bearer=invalid)[0] == 403, repr(subject)
    assert call("POST", "rooms", data=room, bearer=invalid)[0] == 403, repr(subject)
status, rooms_before = call("GET", "rooms", "admin")
assert status == 200
for name in ("Sala\x00A", "\u200B", "\u0301", "Sala\nA", "Sala\u202EABC", "Sala\u2028A"):
    assert call("POST", "rooms", "admin", dict(name=name, capacity=4))[0] == 400, repr(name)
assert call("GET", "rooms", "admin") == (200, rooms_before)
# Reject ambiguous subject, rather than selecting the first of two identities.
ambiguous = token("ana", role="admin", extra_claims={"nameid": "beto"})
assert call("GET", "rooms", bearer=ambiguous)[0] == 403
assert call("GET", "rooms", bearer=token(None, extra_claims={"nameid": "ana"}))[0] == 403
assert call("GET", "rooms", bearer=token(["ana", "beto"]))[0] == 401
status, created = call("POST", "rooms", bearer=token("admin", extra_claims={"role": "user", "roles": ["admin"]}), data=room)
assert status == 201
slot = dict(roomId=created["id"], startsAt="2030-01-05T09:00:00Z", endsAt="2030-01-05T10:00:00Z")
assert call("POST", "bookings", "ana", dict(slot, startsAt="2030-01-05T09:00:00.0000001Z", endsAt="2030-01-05T09:00:00.0000002Z"))[0] == 400
# Accept the minimum timestamp precision PostgreSQL can preserve, then release it.
status, micro = call("POST", "bookings", "ana", dict(slot, endsAt="2030-01-05T09:00:00.000001Z"))
assert status == 201
assert call("DELETE", "bookings/" + str(micro["id"]), "ana")[0] == 204
with concurrent.futures.ThreadPoolExecutor(6) as pool:
    codes = list(pool.map(lambda _: call("POST", "bookings", "ana", slot)[0], range(6)))
assert sorted(codes) == [201] + [409] * 5, codes
status, mine = call("GET", "bookings", "ana")
assert status == 200 and len(mine) == 1
assert call("GET", "bookings", "beto") == (200, [])
path = "bookings/" + str(mine[0]["id"])
assert call("DELETE", path, "beto")[0] == 404
assert call("DELETE", "bookings/2147483647", "beto")[0] == 404
assert call("DELETE", path, bearer=token(None, role="admin"))[0] == 403
assert call("GET", "bookings", "ana")[1] == mine
slot.update(startsAt=slot["endsAt"], endsAt="2030-01-05T11:00:00Z")
assert call("POST", "bookings", "beto", slot)[0] == 201
assert call("DELETE", path, "ana")[0] == 204
print("OK: actor validation, private cancellation, control characters, timestamp precision, concurrent bookings, adjacent intervals")
