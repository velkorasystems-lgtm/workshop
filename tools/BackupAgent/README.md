# Office PC copy (WorkshopDeskBackup)

Keeps a copy of every job document on the garage's own PC, in folders named
`<job number> <vehicle number> <model>`. Documents are removed from the server only after this program
has confirmed the copy, and only 6 months after the job is closed and fully paid.

1. In Workshop Desk, Settings, Office PC copy, add the PC and copy the key that is shown once.
2. Put `WorkshopDeskBackup.exe` in a folder on the PC with a `backup-agent.json` next to it:
   ```json
   { "server": "https://greenauto.velkora.lk", "key": "vwb_...", "folder": "D:\\Garage documents" }
   ```
3. In Windows Task Scheduler, run `WorkshopDeskBackup.exe` every 15 minutes, whether or not the user is signed in.
4. Copy the documents folder to an external hard disk once a week.

Build: `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true`
