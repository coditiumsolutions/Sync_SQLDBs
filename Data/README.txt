Portable SQLite data for Admin / Worker.

Files in this folder are copied into the publish output (live_sync\Data, etc.):
  synchronization.db  - Synchronization projects + attached databases
  management.db       - Users / login (default admin)

Configured via appsettings.json:
  SynchronizationDb:Data/synchronization.db
  ManagementDb:Data/management.db

Update these files before publish so any server gets the same records.
