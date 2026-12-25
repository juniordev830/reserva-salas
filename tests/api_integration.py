"""Exercise only the disposable loopback CI service and its PostgreSQL database."""
import base64
import concurrent.futures
import hashlib
import hmac
import json
import os
import time
import urllib.error
import urllib.request


def encode(value):
    return base64.urlsafe_b64encode(value).decode().rstrip("=")


def token(subject):
    header = encode(b'{"alg":"HS256","typ":"JWT"}')
    claims = dict(sub=subject, role="admin" if subject == "admin" else "user",
                  exp=int(time.time()) + 180, iss="reserva-salas", aud="reserva-salas")
    payload = header + "." + encode(json.dumps(claims).encode())
    signature = hmac.new(os.environ["Jwt__Key"].encode(), payload.encode(), hashlib.sha256)
    return payload + "." + encode(signature.digest())


def call(method, path, actor=None, data=None):
    headers = {"Content-Type": "application/json"}
    if actor:
        headers["Authorization"] = "Bearer " + token(actor)
    request = urllib.request.Request("http://127.0.0.1:5098/api/" + path,
                                     json.dumps(data).encode() if data else None,
                                     headers, method=method)
    try:
        with urllib.request.urlopen(request, timeout=15) as response:
            return response.status, json.loads(response.read() or b"null")
    except urllib.error.HTTPError as error:
        return error.code, None


room = dict(name="Sala A", capacity=4)
assert call("GET", "rooms")[0] == 401
assert call("POST", "rooms", "ana", room)[0] == 403
status, created = call("POST", "rooms", "admin", room)
assert status == 201
slot = dict(roomId=created["id"], startsAt="2030-01-05T09:00:00Z", endsAt="2030-01-05T10:00:00Z")
with concurrent.futures.ThreadPoolExecutor(6) as pool:
    codes = list(pool.map(lambda _: call("POST", "bookings", "ana", slot)[0], range(6)))
assert sorted(codes) == [201] + [409] * 5, codes
status, mine = call("GET", "bookings", "ana")
assert status == 200 and len(mine) == 1
assert call("GET", "bookings", "beto") == (200, [])
path = "bookings/" + str(mine[0]["id"])
assert call("DELETE", path, "beto")[0] == 403
slot.update(startsAt=slot["endsAt"], endsAt="2030-01-05T11:00:00Z")
assert call("POST", "bookings", "beto", slot)[0] == 201
assert call("DELETE", path, "ana")[0] == 204
print("OK: authorization, owner isolation, concurrent bookings, adjacent intervals")
