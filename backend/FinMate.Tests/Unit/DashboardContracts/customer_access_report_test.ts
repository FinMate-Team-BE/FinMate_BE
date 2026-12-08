import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { customerReadDeadline } from '../../../../../FinMate_Dashboard/src/shared/customerAccess.ts';

type Grant = { status: string; revokedAt: string | null; expiresAt: string | null; scopes: string[] };

// Unit report Function535: each selected fixture calls the original Dashboard customerReadDeadline.
// Grants are written as "status|revokedAt|expiresAt|scope+scope" joined by ";", with "null" for an empty field.
// A failed check produces a failed native result and a nonzero process exit code.
function grants(text: string): Grant[] {
  return text === '' ? [] : text.split(';').map(part => {
    const [status, revokedAt, expiresAt, scopes] = part.split('|');
    return { status, revokedAt: revokedAt === 'null' ? null : revokedAt, expiresAt: expiresAt === 'null' ? null : expiresAt, scopes: scopes === '' ? [] : scopes.split('+') };
  });
}

function main(args: string[]): void {
  const bytes = readFileSync(args[0]);
  const fixtureHash = createHash('sha256').update(bytes).digest('hex');
  const document = JSON.parse(bytes.toString('utf8'));
  const selected = new Set<string>(JSON.parse(readFileSync(args[1], 'utf8')));
  let failures = 0;
  for (const data of document.cases) {
    if (!selected.has(data.id)) continue;
    let outcome = 'Passed';
    let error = '';
    try {
      const now = Date.parse(data.input.now);
      const actual = customerReadDeadline(grants(data.input.grants), data.input.scope, now);
      const expected = data.expected.deadline === null ? null : Date.parse(data.expected.deadline);
      if (actual !== expected) throw new Error(`deadline: expected ${expected}, actual ${actual}`);
    } catch (e) {
      outcome = 'Failed'; error = e instanceof Error ? `${e.message}\n${e.stack}` : String(e); failures++;
    }
    const trace = `REPORT_CASE ${JSON.stringify({ caseId: data.id, fixtureSha256: fixtureHash })}`;
    process.stdout.write(JSON.stringify({ Name: data.testName, Outcome: outcome, EndTime: new Date().toISOString(), Output: trace, Error: error }) + '\n');
  }
  process.exitCode = failures === 0 ? 0 : 1;
}

main(process.argv.slice(2));
