# Lessons

What went wrong in this app, so it happens once (DOC-06). Three lines each: what happened, why, what prevents it now. Read this and `base/LESSONS.md` before work. Nothing private (SEC-06).

## A folder named like an ignore rule disappeared from the commits

- **What:** `src/Pages/Data/` and a folder of the base's accounts were never committed; the code built on the machine and failed in a fresh clone.
- **Why:** `.gitignore` had `data/` for the local data folder, and on Windows git matches names without regard to case, so it hid every `Data/` layer folder too.
- **Now:** the ignore rule names the local folder only, with a comment saying why; after a layout change `git status` is read for folders that are missing, not just changed.

## The app read a variable the Compose file no longer sets

- **What:** the image stopped at start with "BASE_DB is missing" after the Compose file was made minimal.
- **Why:** the app's own database access read `BASE_DB` itself instead of asking the base; no test starts the image, so the build and all tests were green.
- **Now:** the app uses the base's `BaseApp.DefaultConnection`; a change to Compose or Dockerfile is only called done after `docker compose up -d --build` has run and the setup page answers.

## An update could lock the app out of its database

- **What:** the production stack's database was made with a random password kept in a file in the volume; a stack file with a fixed password would have failed to connect.
- **Why:** the password lives in the volume of the running stack, not in the Compose file, and a new template knows nothing about it.
- **Now:** `deploy/stack/docker-compose.yml` keeps the existing volume layout and its password file; an update takes a backup of the volume first and never uses `down -v`.

## A rename could lose files

- **What:** a rename moved the folder on disk before the database was committed; a failed commit left files under a name the database did not know.
- **Why:** two stores were changed in the wrong order.
- **Now:** the database is committed first, then the folder is moved; the repair at start heals by hash and quarantines what it cannot place instead of deleting it.
