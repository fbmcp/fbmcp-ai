# The infrastructure checklist

Ask the client's technical contact. Write one entry per item in `xray.json` `infrastructure`, with `status`:

- `ok`: fine as it is;
- `action`: something must change first. Say what in `action`, and who does it;
- `unknown`: nobody could say. Add the question to `open`.

`check.py` stops when an item is missing. Only `database_access` may be left out, when nothing is read from a database.

| Item | Ask | We need |
|---|---|---|
| `host` | Which machine will run the suite: theirs, a virtual one, a rented one? Which system? | 64-bit Linux, or Docker Desktop, on `amd64` or `arm64` |
| `docker` | Is Docker there? Which version? Who may install it? | Docker Engine 24, Compose 2.24, or newer |
| `cpu_memory` | How many processors and how much memory are free? | App: 4 processors and 8 GB at least. Sign-in: 2 and 3 GB more, on the same machine or another |
| `disk` | How much is free? Is it encrypted? | Space for the history, its growth and the backups. Take the size of the exports as a first measure, and check after the first load |
| `network` | Who must reach the portal, and from where? Which host names and certificates? | A name per service for access beyond the machine itself, and ports 80 and 443 for the built-in proxy |
| `proxy` | Is there a reverse proxy already? Must outgoing traffic go through one? | Its rules, when there is one |
| `export_folder` | Where do the exports land? Can the suite's machine read that folder? | A folder the agent can read |
| `export_schedule` | Who or what makes each export, and when is it complete? Is the name dated? Are old ones kept? | One new file per read. The agent waits 30 seconds after the last write |
| `database_access` | Which engine and version, on which host and port? Who can make a read-only user? | A read-only user. For SQL Server it is the only thing that stops writing |
| `sign_in` | Who will use the portal, by role? | Counts of viewers, operators and admins. Every user needs an authenticator app |
| `backups` | What is backed up now, where to, and who restores it? | A place for the database's backups, and someone who tests a restore |
| `retention` | How long must, and may, data be kept? | Days to keep rows, by dataset if they differ |
| `data_protection` | Who answers for data protection? Is there a register, a processor contract, a rule on where data may be? | A name for the contract (outside our files), and whether AI mode may send data to a cloud model |
| `contact` | Who helps on the setup day, and who decides? | Two roles |

The numbers come from the release's `INSTALL.md` (section 1). If it says something else, it is right and this page is old.

Do not scan the client's network, and do not log in to their systems. A person answers, or runs a command you give them and
reads you the result, for example `docker version` or `df -h`.
