# Security policy

VERA is in early development and has no releases yet.

## Supported versions

| Version | Security fixes |
|---|---|
| Latest `internal` | Yes |
| Anything older | No |

Once releases start, only the latest release on `main` gets fixes.

## Reporting a vulnerability

Do not open a public issue.

Report it privately on GitHub: the repository's Security tab, then "Report a vulnerability". Include:

- what the problem is and how to reproduce it,
- the commit or branch you tested,
- what an attacker could do with it.

We reply within 7 days and tell you whether we accept the report. Accepted problems are fixed on `internal` first. We credit you in the fix unless you ask us not to.

## What we care about most

VERA is built to test apps inside closed environments, such as in-house apps and remote sessions, without putting sensitive data at risk. Secrets, personal data and the app's contents should stay inside that environment. The only exception is what the tester chooses to send to a hosted AI model, and even then secrets never leave and personal data is masked first. With the local model, nothing leaves the machine.

**Known limitation:** screenshots sent to a hosted model are not masked yet. Masking is applied to the text VERA sends, but a screenshot goes as it is, so anything visible on screen reaches the model. Screenshot masking is planned for a coming update. Until then, use the local model for apps that show sensitive data, or make sure none is on screen.

A report is in scope when it breaks that promise, for example:

- A secret's real value reaching the model, the logs, screenshots, run files or reports. Only placeholders like `{{secret:name}}` may appear there.
- Model API keys stored anywhere other than Windows Credential Manager.
- Personal data or app contents sent to a hosted model without masking, apart from the screenshot limitation above.
- Text on the screen or in an attached file that makes VERA act on it (prompt injection).
- A risky action (delete, send, pay, anything in `NeverDo`) done without the tester's approval.
- `/file` reading outside the allowed folders.

## Out of scope

- Bugs in the apps VERA tests.
- Problems in Gemini, Ollama or other third-party services: report those to the vendor.
- Attacks that need admin rights on the tester's machine already.
