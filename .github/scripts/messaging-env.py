"""Checks the provider settings of one messaging module and prepares its Cloud Run variables.

Usage: messaging-env.py <secrets.json>. Values come from the step environment. Only names are printed.
"""
import base64
import json
import os
import re
import sys

UNSET = "-"  # Clears a value that an earlier deploy left on the service.

manifest = json.load(open(sys.argv[1], encoding="utf-8"))
prefix = manifest["prefix"]
output = os.environ["GITHUB_OUTPUT"]
problems, lines = [], []


def read(name):
    return (os.environ.get(name) or "").strip()


def check(fields, base):
    known = {f["key"]: f for f in fields}

    def value(key):
        return read(base + key) or known.get(key, {}).get("default") or ""

    for f in fields:
        v, when = value(f["key"]), f.get("requiredWhen")
        if not v:
            if not f.get("generated") and (f.get("required") or (when and value(when["field"]) in when["in"])):
                problems.append(base + f["key"])
        elif (f.get("allowed") and v not in f["allowed"]) or (f.get("pattern") and not re.search(f["pattern"], v)):
            problems.append(base + f["key"])


def emit(fields, base, active):
    for f in fields:
        v = read(base + f["key"]) if active else ""
        encoded = base64.b64encode(v.encode()).decode() if v else UNSET
        if v and f.get("secret"):
            print("::add-mask::" + encoded)
        lines.append(f"{base}{f['key']}_BASE64={encoded}")


profiles = [p.strip().upper() for p in read(prefix + "_PROFILES").split(",") if p.strip()]
accounts = {}
for provider in manifest["providers"]:
    for i in range(1, max(1, manifest["accountsPerProvider"]) + 1):
        accounts[provider["key"] if i == 1 else f"{provider['key']}_{i}"] = provider

if profiles:
    check(manifest["settings"], prefix + "_")
    if any(p not in accounts for p in profiles):
        problems.append(prefix + "_PROFILES")
emit(manifest["settings"], prefix + "_", True)
for name, provider in accounts.items():
    if name in profiles:
        check(provider["fields"], f"{prefix}_{name}_")
    emit(provider["fields"], f"{prefix}_{name}_", name in profiles)

with open(output, "a", encoding="utf-8") as out:
    if problems:
        names = ", ".join(sorted(set(problems)))
        out.write(f"status=Error: {manifest['channel']} settings are missing or invalid: {names}\n")
        print(f"::error::{manifest['channel']} settings are missing or invalid: {names}")
        sys.exit(1)
    if not profiles:
        out.write(f"status=Deployed. {manifest['channel']} has no provider yet and cannot send messages.\n")
        print(f"::warning::{prefix}_PROFILES is empty. The service starts but cannot send messages.")
    out.write("env<<MESSAGING_ENV\n" + "\n".join(lines) + "\nMESSAGING_ENV\n")
