# Legacy Memo retention and recovery

The existing archive format stays in place. No migration runs at startup. Agents can read
legacy Memo records but cannot create, overwrite or delete them. User correction and
deletion events remain authoritative, including after reconnect. A deletion retains its
correction record (tombstone). Journal V5 readers should select only `diary`. Keep the
existing clipping reader and discussion link available while Topics is active.

## Before any separately authorized migration

1. Identify each backend, active profile, state root and role independently. Hermes uses
   `HERMES_HOME/mash-data/<roleId>` or the configured `MASH_DESKTOP_STATE/mash-data/<roleId>`.
   Never combine archives by role ID alone. Do not follow junctions or symbolic links.
2. Arrange a quiescent snapshot with the owner. Copy the complete `journal.json` as a unit
   (entries and corrections) into access-restricted local backup storage outside the
   repository. Preserve associated `topic-feedback.json`, `proactive.json`, and matching
   Stage role data (`relationship-profile.v1.json`, backend-specific or legacy
   `journal-mirror.json` and `journal-read.json` where present). Record absent files as
   absent. Exclude credentials, environment files and Hermes native memory.
3. Check hashes, parse each copy offline and compare per-chapter counts, IDs, timestamps,
   correction order and tombstones with the source. Keep the manifest private. Never
   publish raw records or merge a stale mirror into the authoritative archive.
4. Rehearse restore in an isolated root with networking and automation disabled. Confirm
   corrections override recalled facts, deleted IDs stay absent after replay, retries are
   idempotent, and clipping references still resolve. Stop on any mismatch.

## Rollback

Retain the original snapshot and the newer state separately. With explicit restore
approval, stop writers, verify the target backend/profile/role and restore a matching
snapshot as a set. Resolve any newer user corrections and deletions before reconnecting.
Recheck the overlay and mirror after synchronization. Never mass-import Memo into
`MEMORY.md` or `USER.md`, delete legacy records automatically, or alter scheduled tasks.
