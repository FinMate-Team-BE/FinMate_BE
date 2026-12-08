"""Independent Markdown/fixture/native-result gate, required before Excel transfer.

This checks the representation and pinned reviewed test mapping. Semantic review
of the assertions is recorded in docs/unit-test-report/reviews, not inferred
from a passing test or a matching generated document.
"""
import argparse
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from pathlib import Path


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def tables(text):
    group = []
    for line in text.splitlines() + ['']:
        if line.startswith('| '):
            group.append([v.strip().replace('\\|', '|') for v in re.split(r'(?<!\\)\|', line)[1:-1]])
        elif group:
            assert len(group) >= 2 and all(len(row) == len(group[0]) for row in group), 'Malformed Markdown table'
            yield group[0], group[2:]
            group = []


def value(v):
    if v is None: return 'null'
    if isinstance(v, bool): return str(v).lower()
    if isinstance(v, (dict, list)): raise AssertionError('Add and review an explicit formatter for structured inputs')
    s = str(v)
    if not s: return '[empty string]'
    if s.isspace() and set(s) == {' '}: return f'[{len(s)} spaces]'
    if re.fullmatch(r'a+@example\.com',s) and len(s)>100: return f'Email{len(s)}: {len(s)-12} letters a followed by @example.com'
    if re.fullmatch(r'A+',s) and len(s)>=100: return f'Name{len(s)}: {len(s)} letters A'
    if re.fullmatch(r'x+',s) and len(s)>=100: return f'Text{len(s)}: {len(s)} letters x'
    return s.replace('\0', '\\u0000').replace('\t', '\\t').replace('\r', '\\r').replace('\n', '\\n')


def label(s):
    if s == '[empty string]': return '""'
    m = re.fullmatch(r'\[(\d+) spaces\]', s)
    if m: return 'Spaces' + m[1]
    m = re.match(r'^(Email\d+|Name\d+|Text\d+|QR[A-Za-z0-9]+|StateIssued|HandoffIssued|NamePadded|ColorPadded): ', s)
    return m[1] if m else s


def inline(s):
    if '`' in s: return '`` ' + s + ' ``'
    if s != s.strip() or '  ' in s: return '`' + json.dumps(s, ensure_ascii=False) + '`'
    if s == '""' or re.search(r'[<>]', s) or any(x in s for x in ('\\u0000', '\\t', '\\r', '\\n')):
        return '`' + s + '`'
    return s


def expected_pairs(cases, section):
    pairs = {}
    for c in cases:
        if section == 'Condition':
            items = [('Precondition', p) for p in c['preconditions']]
            hidden = c.get('preconditionFields', [])
            for k, v in c['input'].items():
                if k in hidden: continue
                formatted = value(v)
                if k in c.get('valueLabels', {}): formatted = c['valueLabels'][k] + ': ' + formatted
                items.append((k, formatted))
        else:
            items = [(x['field'], x['value']) for x in c['expected']['confirmations']]
        for key in items:
            pairs.setdefault(key, set()).add(c['utcId'])
    fields = list(dict.fromkeys(k[0] for k in pairs))
    return {k: pairs[k] for f in fields for k in pairs if k[0] == f}


def verify_section(text, cases, section):
    next_section = 'Confirm' if section == 'Condition' else 'Result'
    text = text.split('## ' + section + '\n', 1)[1].split('## ' + next_section + '\n', 1)[0]
    ts = list(tables(text))
    assert ts[0][0] == ['Field', 'Values']
    wanted = expected_pairs(cases, section)
    fields = list(dict.fromkeys(k[0] for k in wanted))
    assert [r[0] for r in ts[0][1]] == ['**' + f + '**' for f in fields], 'Missing/repeated/reordered fields'
    assert [r[1] for r in ts[0][1]] == ['; '.join(inline(label(v)) for f, v in wanted if f == field) for field in fields], 'Inventory differs from executable fixture'
    ids = [c['utcId'] for c in cases]
    actual = {}
    actual_labels = {}
    for headers, rows in ts[1:]:
        if headers == ['Value label', 'Meaning']:
            for k,v in rows:
                k=k.strip('`')
                assert k not in actual_labels, 'Repeated value label'
                actual_labels[k]=v
            continue
        assert headers[0] == 'UTCID' and 1 <= len(headers) - 1 <= 7
        assert [r[0] for r in rows] == ids, 'UTCID order/count differs'
        for i, header in enumerate(headers[1:], 1):
            key = tuple(header.strip('`').split(' = ', 1))
            assert len(key) == 2 and key not in actual, 'Repeated matrix column'
            assert all(r[i] in ('', 'O') for r in rows), 'Invalid mark'
            actual[key] = {r[0] for r in rows if r[i] == 'O'}
    expected = {(f, label(v)): marked for (f, v), marked in wanted.items()}
    expected_labels = {}
    for _,v in wanted:
        k=label(v)
        if k==v: continue
        meaning='Empty string.' if v=='[empty string]' else (re.fullmatch(r'\[(\d+) spaces\]',v)[1]+' space characters.' if v.startswith('[') else v.split(': ',1)[1])
        expected_labels[k]=inline(meaning)
    assert actual_labels==expected_labels, 'Value label definitions differ from fixture'
    assert actual == expected, section + ' O matrix differs from executable fixture'
    return sum(len(x) for x in actual.values())


def native_results(run):
    rows = []
    trx = run / 'results.trx'
    if trx.exists():
        ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
        for node in ET.parse(trx).findall('.//t:UnitTestResult', ns):
            rows.append(dict(Name=node.attrib['testName'], Outcome=node.attrib['outcome'],
                             Output=node.findtext('t:Output/t:StdOut', '', ns)))
    native = run / 'native-results.json'
    if native.exists(): rows.extend(read(native))
    result = {}
    for r in rows:
        assert r['Name'] not in result, 'Duplicate native result'
        result[r['Name']] = r
    return result


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--repo', type=Path, required=True)
    ap.add_argument('--run', type=Path, required=True)
    ap.add_argument('--guide-dir', type=Path)
    args = ap.parse_args()
    repo, run = args.repo, args.run
    guide_dir = args.guide_dir or run / 'markdown'
    fixture = repo / 'backend/FinMate.Tests/Fixtures/UnitReport/report-cases.json'
    summary = read(run / 'summary.json') if (run / 'summary.json').exists() else None
    fixture_sha = sha(fixture)
    executed = read(run / 'executed-case-catalog.json')
    assert sha(run / 'executed-case-catalog.json') == fixture_sha, 'Fixture changed after execution'
    ledger = read(run / 'cases.json')
    if isinstance(ledger, dict): ledger = [ledger]
    ids = {r['Function'] for r in ledger if int(r['Function'][8:]) >= 168}
    cases = [c for c in executed['cases'] if c['functionId'] in ids]
    lock = read(run / 'source-lock.json')
    for p in lock['files']:
        assert sha(repo / p['path']) == p['sha256'], 'Reviewed source changed: ' + p['path']
    native = native_results(run)
    reviews = {}
    for p in (repo / 'docs/unit-test-report/reviews').glob('*.json'):
        for r in read(p)['functions']:
            assert r['functionId'] not in reviews, 'Duplicate semantic review'
            reviews[r['functionId']] = r
    results = []
    for fid in sorted(ids, key=lambda s: int(s[8:])):
        subset = [c for c in cases if c['functionId'] == fid]
        review = reviews[fid]
        for anchor in review['codeAnchors']:
            code = (repo / anchor['file']).read_text(encoding='utf-8-sig')
            assert anchor['text'] in code, 'Semantic review anchor changed'
        assert set(review['caseIds']) == {c['id'] for c in subset}, 'Cases lack semantic review'
        assert review['duplicatePurposeReview'] and review['inputAndAssertionReview']
        md = guide_dir / (fid + '.md')
        text = md.read_text(encoding='utf-8-sig')
        assert re.findall(r'^## (.+)$', text, re.M) == ['Condition','Confirm','Result','Test code location']
        condition_marks = verify_section(text, subset, 'Condition')
        confirm_marks = verify_section(text, subset, 'Confirm')
        result_table = list(tables(text.split('## Result\n', 1)[1]))
        assert len(result_table) == 1 and result_table[0][0] == ['UTCID','Type (N/A/B)','Passed/Failed','Defect ID']
        expected_rows = []
        for c in subset:
            actual = native[c['testName']]
            assert actual['Outcome'] in ('Passed', 'Failed'), 'Unexecuted case'
            trace = [json.loads(s[12:]) for s in actual.get('Output', '').splitlines() if s.startswith('REPORT_CASE ')]
            if c['sourceMode'] == 'executable-fixture':
                assert trace == [{'caseId':c['id'],'fixtureSha256':fixture_sha}], 'Native fixture identity differs'
            result = 'P' if actual['Outcome'] == 'Passed' else 'F'
            defect = c['expected'].get('defectId', '') if result == 'F' else ''
            rows = [r for r in ledger if r['Function'] == fid and r['UTCID'] == c['utcId']]
            assert len(rows) == 1
            r = rows[0]
            assert (r['Type'],r['Result'],r['DefectID'],r['TestName']) == (c['type'],result,defect,c['testName'])
            assert json.loads(r['Input']) == c['input'] and json.loads(r['Expected']) == c['expected']
            assert r['SourceSHA256'] == sha(repo / c['sourceFile'])
            expected_rows.append([c['utcId'],c['type'],result,defect])
        assert result_table[0][1] == expected_rows, 'Markdown result differs from native evidence'
        expected_paths = {str((repo / c['sourceFile']).resolve()).replace('\\','/') for c in subset}
        actual_paths = set(re.findall(r'\]\(([^)]+)\)', text.split('## Test code location\n', 1)[1]))
        assert actual_paths == expected_paths and all(Path(p).is_file() for p in actual_paths)
        results.append(dict(functionId=fid,cases=len(subset),conditionMarks=condition_marks,confirmMarks=confirm_marks,
                            markdown=str(md),markdownSHA256=sha(md),testSources=sorted(expected_paths)))
    proof = dict(gate='PASSED',fixtureSHA256=fixture_sha,run=str(run),guideDirectory=str(guide_dir),
                 functions=results,scope='New functions only; original 167 retain their earlier verified evidence.')
    (run / 'markdown-verification.json').write_text(json.dumps(proof,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(f'Markdown gate passed: {len(results)} functions / {len(cases)} cases; exact inputs, confirmations, marks, native results and test locations.')


if __name__ == '__main__': main()
