"""Compare git-show blob vs working copy line-ending shape for a few files."""
import subprocess
import re

files = [
    "src/AEAssist4.CombatRoutine.Ai/Planning/PlannerState.cs",
    "src/AEAssist.ACR.BardAI/Bard/BardDotRefreshGate.cs",
    "test/AEAssist4.CombatRoutine.Tests/Bard/BardActionTargetingTests.cs",
    "tools/AEAssist4.BardAI.Trainer/Program.cs",
    "src/AEAssist4/App.cs",
]


def shape(b: bytes) -> str:
    nl = b.count(b"\n")
    crlf = b.count(b"\r\n")
    lone = len(re.findall(rb"(?<!\r)\n", b))
    return f"newlines={nl} crlf={crlf} loneLF={lone} bom={b.startswith(bytes([0xEF,0xBB,0xBF]))} endsNL={b.endswith(bytes([10]))}"


for f in files:
    r = subprocess.run(["git", "show", f"HEAD:{f}"], capture_output=True)
    h = r.stdout
    try:
        w = open(f, "rb").read()
    except FileNotFoundError:
        print(f, "WORK MISSING")
        continue
    print(f)
    print("   HEAD:", shape(h))
    print("   WORK:", shape(w))
