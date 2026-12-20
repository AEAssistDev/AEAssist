import re
for f, mode in [('README.md', 'head'),
                ('src/AEAssist4/Modules/CombatRoutine/RotationPanel.cs', 'both')]:
    s = open(f).read()
    s = re.sub(r'<<<<<<< HEAD\n(.*?)=======\n(.*?)>>>>>>> [^\n]*\n',
               lambda m: m.group(1) if mode == 'head' else m.group(1) + m.group(2),
               s, flags=re.S)
    open(f, 'w').write(s)
print('ok')
