# Privacy policy

[Em português](PRIVACIDADE.md)

Lastro records everything on your own PC. There is no account, no telemetry and no advertising, and the project has no server.

## What stays on your PC

Temperatures, speeds, usage, energy, network totals per program, Windows events and your settings. The history is kept in `C:\ProgramData\Lastro`, or in the folder set up on your PC. You can erase it when uninstalling. Lastro does not record window titles, command lines or remote addresses. Recording the names of the sites each program talks to is optional and comes turned off.

## When Lastro uses the internet

| When | Where it goes | What it sends |
| --- | --- | --- |
| When it opens and once an hour, to see if there is a new version. You can turn this off in Settings | GitHub | A plain request, with nothing about you or your PC |
| When you click to update Lastro | GitHub | The request for the file |
| When you look for updates to programs or drivers, and once a week by itself. You can change the interval or turn it off in Settings | Windows Package Manager and Windows Update, run by Windows itself | What Windows sends for them |
| In the same search, if there is an NVIDIA card | NVIDIA | The card model and the Windows version |
| When you click to install the NVIDIA driver | NVIDIA | The request for the file |
| When you accept the PawnIO driver in the installer | Windows Package Manager, from the driver's official address | What Windows sends for it |

As with any internet access, these services see your IP address. Their policies apply: [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement), [Microsoft](https://privacy.microsoft.com/privacystatement), [NVIDIA](https://www.nvidia.com/en-us/about-nvidia/privacy-policy/).

The compatibility report is only text on your screen. Nothing is sent unless you copy it and post it yourself.
