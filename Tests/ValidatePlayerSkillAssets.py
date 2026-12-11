"""核对本次 CSV/SO、正式引用、层级与编译源码。仅使用标准库，不启动 Unity。"""
from pathlib import Path
import hashlib
import json
import math
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / (sys.argv[1] if len(sys.argv) > 1 else 'Builds/Player-Skills')


def read(path):
    return path.read_text(encoding='utf-8-sig')


def need(value, message):
    if not value:
        raise AssertionError(message)


errors, compared = [], 0


def compare_map(wanted, block, indent, path):
    """读取 Unity 序列化定义使用的标量和缩进数组；不冒充完整 YAML 解析器。"""
    global compared
    fields = list(re.finditer(r'^' + ' ' * indent + r'(\w+):([^\n]*)\n?', block, re.M))
    actual = {m[1]: (m[2].strip(), block[m.end():fields[i + 1].start() if i + 1 < len(fields) else len(block)])
              for i, m in enumerate(fields)}
    for key, value in wanted.items():
        label = path + '.' + key
        if key not in actual:
            if value not in (None, '', 0, False, []):
                errors.append(label + ' missing')
            continue
        raw, tail = actual[key]
        if isinstance(value, list):
            starts = [] if raw == '[]' else list(re.finditer(r'^' + ' ' * indent + r'- ', tail, re.M))
            parts = []
            for i, match in enumerate(starts):
                part = tail[match.start():starts[i + 1].start() if i + 1 < len(starts) else len(tail)]
                parts.append(' ' * (indent + 2) + part[indent + 2:])
            if len(parts) != len(value):
                errors.append(label + ' array length')
                continue
            for i, item in enumerate(value):
                need(isinstance(item, dict), 'Unsupported array: ' + label)
                compare_map(item, parts[i], indent + 2, label + f'[{i}]')
        else:
            compared += 1
            if raw.startswith('"'):
                raw = json.loads(raw)
            if isinstance(value, (float, int)):
                try:
                    equal = math.isclose(float(value), float(raw), rel_tol=1e-9, abs_tol=1e-9)
                except ValueError:
                    equal = False
            else:
                equal = (value or '') == (raw or '')
            if not equal:
                errors.append(label + f': {value!r} != {raw!r}')


catalog = json.loads(read(OUTPUT / 'Catalog.json'))
identifiers = {'player.skills', 'skill.playerDodge', 'skill.fragGrenade', 'buff.playerDodgeInvulnerability',
               'buff.fragGrenadeDamage', 'supply.fragGrenade', 'supply.medkit', 'supply.stimulant',
               'drop.normal', 'Ability.Movement', 'dash.boss', 'dash.elite', 'skill.bossSlam'}
for definition in catalog:
    identifier = definition['Data']['Id']
    if identifier not in identifiers:
        continue
    path = ROOT / 'Assets/CombatConfig/Definitions' / (identifier + '.asset')
    block = read(path).split('  Data:\n', 1)[1]
    block = re.split(r'^  \w+:', block, maxsplit=1, flags=re.M)[0]
    compare_map(definition['Data'], block, 4, identifier)
need(not errors, '\n'.join(errors))

metadata = {}
for folder in ('Assets', 'Packages', 'Library/PackageCache'):
    for path in (ROOT / folder).rglob('*.meta'):
        match = re.search(r'^guid: (\w+)', read(path), re.M)
        if match:
            metadata[match[1]] = path.with_suffix('')

paths = [ROOT / name for name in ('Assets/Scenes/Survival.unity', 'Assets/CombatConfig/FragmentationGrenade.prefab',
         'Assets/CombatConfig/GrenadePickup.prefab', 'Assets/UI/SurvivalEffectPresentation.asset',
         'Assets/CombatConfig/CombatCatalog.asset', 'Assets/Prefab/Enemeies/EliteEnemy.prefab',
         'Assets/Prefab/Enemeies/BossEnemy.prefab')]
references = 0
for path in paths:
    source = read(path)
    object_ids = re.findall(r'^--- !u!\d+ &(\d+)', source, re.M)
    need(len(object_ids) == len(set(object_ids)), 'Duplicate local ID: ' + str(path))
    need('\\n--- !u!' not in source, 'Escaped YAML newline: ' + str(path))
    for match in re.finditer(r'\{fileID: (-?\d+)(?:, guid: (\w+), type: (\d+))?\}', source):
        file_id, guid = match[1], match[2]
        if file_id == '0':
            continue
        references += 1
        if not guid:
            need(file_id in object_ids, 'Missing local ID: ' + file_id + ' in ' + str(path))
        elif not guid.startswith('0000000000000000'):
            need(guid in metadata, 'Missing GUID: ' + guid + ' in ' + str(path))
            external = metadata[guid]
            if external.suffix in ('.asset', '.prefab', '.mat'):
                # Unity 对整份 Prefab 的外部引用使用虚拟主对象 ID，不要求 YAML 中存在同号锚点。
                if external.suffix == '.prefab' and file_id == '100100000':
                    continue
                need(re.search(r'^--- !u!\d+ &' + re.escape(file_id) + r'(?:\s|$)', read(external), re.M),
                     'Missing external object: ' + file_id + ' in ' + str(external))

scene = read(paths[0])
blocks = {int(re.search(r'&(\d+)', b)[1]): b for b in re.findall(r'^--- !u!\d+ &[^\n]+\n.*?(?=^--- !u!|\Z)', scene, re.M | re.S)}
need('aimCamera: {fileID: 519420031}' in blocks[994200010], 'Camera binding')
need('m_LocalScale: {x: 0.8, y: 0.8, z: 1}' in blocks[920000002], 'Player visual scale changed')
need('dodgeAfterimage: {fileID: 994200014}' in blocks[994200010] and 'dodgeTrail:' not in scene, 'Afterimage binding')
afterimage_guid = re.search(r'^guid: (\w+)', read(ROOT / 'Assets/Scripts/Survival/Presentation/PlayerDodgeAfterimage.cs.meta'), re.M)[1]
need('guid: ' + afterimage_guid in blocks[994200014], 'Afterimage component type')
need('  - {fileID: 940000005}\n  - {fileID: 940000010}' in blocks[994200014], 'Body/arms snapshot sources')
need('sortingGroup: {fileID: 940000100}' in blocks[994200014], 'Afterimage sorting group')
need('  - {fileID: 994200012}' in blocks[23023501], 'Afterimage parent link')
need('m_Father: {fileID: 23023501}' in blocks[994200012], 'Afterimage child link')
elite_guid = re.search(r'^guid: (\w+)', read(ROOT / 'Assets/CombatConfig/Definitions/dash.elite.asset.meta'), re.M)[1]
boss_guid = re.search(r'^guid: (\w+)', read(ROOT / 'Assets/CombatConfig/Definitions/dash.boss.asset.meta'), re.M)[1]
need('guid: ' + elite_guid in read(paths[-2]) and 'guid: ' + boss_guid not in read(paths[-2]), 'Elite has separate dash settings')
need('guid: ' + boss_guid in read(paths[-1]), 'Boss keeps its dash settings')

hashes = json.loads(read(OUTPUT / 'CompileSourceHashes.json'))
changed = [name for name, digest in hashes.items() if hashlib.sha256((ROOT / name).read_bytes()).hexdigest() != digest]
need(not changed, 'Sources changed after compile: ' + str(changed))
record = dict(catalogDefinitions=len(catalog), checkedDefinitions=len(identifiers), comparedValues=compared,
              references=references, compiledSourceHashesMatch=True, status='passed')
(OUTPUT / 'AssetValidation.json').write_text(json.dumps(record, indent=2), encoding='utf-8')
print(json.dumps(record))
