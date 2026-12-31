// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { afterEach, describe, expect, it } from 'vitest';
import { refusal } from '../api/client';
import { serverText, translatedServerTexts } from './serverMessages';

const root = join(process.cwd(), '..');
const files = (dir: string): string[] =>
  readdirSync(dir, { withFileTypes: true }).flatMap((e) =>
    e.isDirectory()
      ? ['bin', 'obj', 'Migrations', 'Commands'].includes(e.name)
        ? []
        : files(join(dir, e.name))
      : e.name.endsWith('.cs')
        ? [join(dir, e.name)]
        : [],
  );

/** The string literals of a C# file: each value in an interpolated one becomes {}, and "a" + "b" is one text. */
function literals(s: string): { text: string; start: number; end: number }[] {
  const out: { text: string; start: number; end: number }[] = [];
  let i = 0;
  let last: { text: string; start: number; end: number } | null = null;
  while (i < s.length) {
    if (s.startsWith('//', i)) {
      const e = s.indexOf('\n', i);
      i = e < 0 ? s.length : e;
      continue;
    }
    if (s.startsWith('/*', i)) {
      i = s.indexOf('*/', i) + 2;
      continue;
    }
    if (s[i] === "'") {
      i += s[i + 1] === '\\' ? s.indexOf("'", i + 3) - i + 1 : 3;
      continue;
    }
    if (s.startsWith('"""', i) || s.startsWith('$"""', i) || s.startsWith('$$"""', i)) {
      const a = s.indexOf('"""', i) + 3;
      i = s.indexOf('"""', a) + 3;
      last = null;
      continue;
    }
    if (s.startsWith('@"', i)) {
      i += 2;
      while (i < s.length) {
        if (s[i] === '"') {
          if (s[i + 1] === '"') {
            i += 2;
            continue;
          }
          break;
        }
        i++;
      }
      i++;
      last = null;
      continue;
    }
    if (s[i] === '"' || s.startsWith('$"', i)) {
      const start = i;
      const inter = s[i] === '$';
      i += inter ? 2 : 1;
      let t = '';
      while (i < s.length && s[i] !== '"') {
        if (s[i] === '\\') {
          const c = s[i + 1];
          t += c === 'n' ? '\n' : c === 'u' ? String.fromCharCode(parseInt(s.slice(i + 2, i + 6), 16)) : c;
          i += c === 'u' ? 6 : 2;
          continue;
        }
        if (inter && s[i] === '{' && s[i + 1] !== '{') {
          let d = 0;
          for (;;) {
            if (s[i] === '"') {
              i++;
              while (s[i] !== '"') i += s[i] === '\\' ? 2 : 1;
            } else if (s[i] === '{') d++;
            else if (s[i] === '}' && --d === 0) break;
            i++;
          }
          i++;
          t += '{}';
          continue;
        }
        if (inter && (s.startsWith('{{', i) || s.startsWith('}}', i))) {
          t += s[i];
          i += 2;
          continue;
        }
        t += s[i++];
      }
      i++;
      if (last && /^\s*\+\s*$/.test(s.slice(last.end, start))) {
        last.text += t;
        last.end = i;
      } else {
        last = { text: t, end: i, start };
        out.push(last);
      }
      continue;
    }
    i++;
  }
  return out;
}

/** Files whose texts never answer a request of a screen: documents, mails, prompts, logs, metrics and what only programs read. */
const elsewhere = [
  'Api/Auth/AuthenticationSetup.cs',
  'Api/Endpoints/IngestEndpoints.cs',
  'Api/Http/McpServer.cs',
  'Domain/Communications/IssueNotices.cs',
  'Domain/Notifications/Webhooks.cs',
  'Domain/PublicAdvisories/PublicTexts.cs',
  'Infrastructure/Advisories/AdvisorySync.cs',
  'Infrastructure/Advisories/NvdRecords.cs',
  'Infrastructure/Advisories/OsvRecords.cs',
  'Infrastructure/Ai/AiAdvisoryFeatures.cs',
  'Infrastructure/Ai/AiDataFeatures.cs',
  'Infrastructure/Ai/AiProviders.cs',
  'Infrastructure/Ai/AiReportFeatures.cs',
  'Infrastructure/Alerts/AlertChannels.cs',
  'Infrastructure/Alerts/AlertEngine.cs',
  'Infrastructure/Assistant/AssistantTools.cs',
  'Infrastructure/Campaigns/CampaignReports.cs',
  'Infrastructure/Campaigns/EvidencePacks.cs',
  'Infrastructure/Communications/NoticeJobs.cs',
  'Infrastructure/CustomerScans/ReplyDocuments.cs',
  'Infrastructure/CustomerScans/ScanAnswers.cs',
  'Infrastructure/DependencyInjection.cs',
  'Infrastructure/Evidence/FleetReports.cs',
  'Infrastructure/Evidence/IngestEvent.cs',
  'Infrastructure/Findings/FindingReport.cs',
  'Infrastructure/InstalledBase/CsvTemplates.cs',
  'Infrastructure/Notifications/MailTexts.cs',
  'Infrastructure/Persistence/KeyEncryption.cs',
  'Infrastructure/Persistence/ProductionGuards.cs',
  'Infrastructure/Platform/Operations.cs',
  'Infrastructure/PublicAdvisories/CsafDocuments.cs',
  'Infrastructure/Reporting/ReportBriefs.cs',
  'Infrastructure/Reports/ReportWords.cs',
  'Infrastructure/Strategies/PatchExports.cs',
  'Infrastructure/TechnicalFiles/TechnicalFilePackages.cs',
  'Infrastructure/TechnicalFiles/TechnicalFileTexts.cs',
  'Infrastructure/Upgrades/UpgradeWords.cs',
];
/** Single texts of other files that go into a prompt, a Jira issue or a message to a customer. */
const notRefusals = new Set([
  'This is a connection test. Answer with exactly one JSON object {"text": "ok"} and nothing else.',
  'A connection test takes no references.',
  'Synthetic connection test.',
  'Created from an Aftory campaign task ({}).',
  'Closing this issue does not close the task or mark anything as fixed in Aftory: only evidence from the installations does.',
  'SMTP {}.',
  'HTTP {}.',
  'Pierwsze wydanie.',
  'First release.',
  'This updates our earlier message about vulnerability {}{} in {}.',
  'We are writing about vulnerability {}{} in {}.',
  'Fix: version {} contains a verified fix.',
  'Recommended action: update to version {} by {}.',
  'Recommended action: update to version {}.',
  'Fix: there is no verified fix yet. We will write again when one is available.',
  'Planowany termin: {}.',
  'Target date: {}.',
  'Questions: reply to this message or write to {}.',
  'Questions: reply to this message.',
  'This message is about your installations only. Sending it does not update any system.',
]);

const all = ['Api', 'Domain', 'Infrastructure'].flatMap((p) => files(join(root, p)));
const texts = all.map((file) => {
  const source = readFileSync(file, 'utf8');
  return { file: relative(root, file).replaceAll('\\', '/'), source, literals: literals(source) };
});

describe('server messages', () => {
  afterEach(() => {
    document.documentElement.lang = 'en';
  });

  it('has Polish words for every sentence the server may refuse with', () => {
    expect(elsewhere.filter((f) => !texts.some((x) => x.file === f))).toEqual([]);
    const missing = new Set<string>();
    let seen = 0;
    for (const { file, source, literals: found } of texts) {
      if (elsewhere.includes(file)) continue;
      for (const { text, start } of found) {
        if (!/^[\p{Lu}0-9“'{].*[.!?]$/u.test(text) || /[ąćęłńóśźż]/i.test(text)) continue;
        if (!text.includes(' ') && !/^[A-Z][a-z]+\.$/.test(text)) continue;
        const statement = source.slice(Math.max(source.lastIndexOf(';', start), source.lastIndexOf('{\n', start)) + 1, start);
        if (/Exception\(|Log\w*\(|logger|Summary\(|Description|throw /.test(statement)) continue;
        seen++;
        if (!translatedServerTexts.has(text) && !notRefusals.has(text)) missing.add(`${file}: ${text}`);
      }
    }
    expect(seen).toBeGreaterThan(700);
    expect([...missing]).toEqual([]);
  });

  it('has no words for a sentence the server no longer says', () => {
    const said = new Set(texts.flatMap((x) => x.literals.map((l) => l.text)));
    expect([...translatedServerTexts].filter((x) => !said.has(x))).toEqual([]);
  });

  it('puts the values of a sentence where the Polish one needs them, and leaves an unknown one as it is', () => {
    expect(serverText('Between 1 and 200 characters.')).toBe('Od 1 do 200 znaków.');
    expect(serverText('Between 3 and 64 characters.')).toBe('Od 3 do 64 znaków.');
    expect(serverText("A customer with the identifier 'ACME (1)' already exists.")).toBe('Klient o identyfikatorze „ACME (1)” już istnieje.');
    expect(serverText('Something new.')).toBe('Something new.');
  });

  it('translates a refusal only on a Polish screen and keeps what the server said', async () => {
    const errors = { phone: ['Required.'] };
    expect((await refusal(400, 'The request is invalid.', errors)).errors).toEqual(errors);
    document.documentElement.lang = 'pl';
    const polish = await refusal(400, 'The request is invalid.', errors, 'x');
    expect([polish.detail, polish.errors, polish.code]).toEqual(['Nieprawidłowe zapytanie.', { phone: ['Pole wymagane.'] }, 'x']);
    expect(polish.said).toBe('The request is invalid. Required.');
  });
});
