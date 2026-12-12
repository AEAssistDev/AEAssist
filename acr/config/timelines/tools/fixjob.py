import json, re, subprocess, sys, os

CLI = 'Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll'
CAP = 'Output/Release/TimelineSkills/capabilities'

REMOVABLE = {
    'L3-CD-CONFLICT',
    'L3-DAMAGE-TYPE-MISMATCH',
    'L3-EFFECTIVE-AGAINST-MISMATCH',
}

def validate(enc, job, report):
    subprocess.run(['dotnet', CLI, 'validate', '--level=L3', '--encounter', enc,
                    '--job', job, '--capabilities', CAP, '--json', report],
                   capture_output=True)
    with open(report, encoding='utf-8') as f:
        return json.load(f)

def main():
    enc, job, profile, max_rounds = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]) if len(sys.argv) > 4 else 12
    report = job + '.l3report.json'
    for rnd in range(max_rounds):
        rep = validate(enc, job, report)
        bad = {}
        for fd in rep.get('findings', []):
            code = fd.get('code') or ''
            if code not in REMOVABLE:
                continue
            m = re.search(r'#mitigationPlan\[(\d+)\]', fd.get('location') or fd.get('detail') or '')
            if m:
                bad[int(m.group(1))] = code
        if not bad:
            print(f'FIXJOB {job} passed={rep.get("passed")} round={rnd} remaining={len(rep.get("findings", []))}')
            if not rep.get('passed'):
                for fd in rep.get('findings', [])[:6]:
                    print('  ', fd.get('code'), str(fd.get('detail'))[:150])
            return 0
        doc = json.load(open(job, encoding='utf-8'))
        plan = doc.get('mitigationPlan') or []
        for i in sorted(bad, reverse=True):
            if 0 <= i < len(plan):
                del plan[i]
        doc['mitigationPlan'] = plan
        # 重建 id 顺序无关紧要，保留其余字段
        with open(job, 'w', encoding='utf-8') as f:
            json.dump(doc, f, ensure_ascii=False, indent=2)
        print(f'FIXJOB round={rnd} removed={len(bad)} left={len(plan)}')
    print(f'FIXJOB {job} FAILED after {max_rounds} rounds')
    return 1

if __name__ == '__main__':
    sys.exit(main())
