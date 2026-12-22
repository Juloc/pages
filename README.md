# Pages

Pages keeps small static websites: give a site a name, put its files in, look at the draft, publish it under its own address.

![The list of sites on a wide screen: each site with its state, its address state, its number of files and its size](docs/screenshots/list-wide-light.png)

## What it does

- **A site in minutes.** Give it a name, upload files or a whole folder, and edit small text files right in the browser. The size and the file limits are always in view.
- **Update from a script.** Replace all files of a site from a script on a server with a key, no browser needed (you free it once in Settings).
- **Nothing gets lost.** Every change of a site's files keeps the state before: look at what changed and bring a state back with one press. A deleted site can be restored for 30 days.
- **Drafts stay private.** A draft is seen by you alone, through a preview link that works once and for a short time.
- **Share and finish.** A published site shows its address as a QR code, and a file `404.html` becomes your own page for wrong addresses.
- **Publishing makes the address.** With the family's proxy app connected, publishing asks it for the address and the certificate, and taking a site back removes them. You see the state of the address while it is made.
- **It tells you.** A notice when an address is refused or a certificate has been missing for an hour.
- **A widget for the desk.** How many sites are online and whether one has a problem, or the three changed last, on the desk of the family's hub.
- **Safe by default.** Every site has its own address and strict security headers, no directory listings and no hidden files. A site can never reach the app itself or another site.
- **Works on its own.** One container and its database; signing in through the hub of the family is optional. It speaks German and English and follows your light or dark setting.

## On the phone and on a wide screen

| | |
|---|---|
| ![The list of sites on a phone in light mode](docs/screenshots/list-phone-light.png) | ![The list of sites on a phone in dark mode](docs/screenshots/list-phone-dark.png) |
| ![One site on a phone: publishing, the state of its address and its files](docs/screenshots/site-phone-light.png) | ![The form for a new site on a phone](docs/screenshots/new-phone-light.png) |

![One site on a wide screen in dark mode: publishing, the state of its address, the one upload box for files and folders, and its files](docs/screenshots/site-wide-dark.png)

![A site that is close to its limits, with the meters nearly full, on a wide screen](docs/screenshots/busy-wide-light.png)

![The settings on a wide screen: domain, preview address and the proxy app](docs/screenshots/settings-wide-light.png)

## Install

You need Docker with Compose. In the folder of this repository:

```bash
docker compose up -d --build
```

```bash
docker compose logs app
```

Open `http://localhost:8080`. At the first start the setup asks for the setup code from the log, then creates the first account
(password, authenticator app, recovery codes). There is nothing to configure in files: the settings live in the app. The sites themselves are served on port 8081 of this machine, chosen by their host name.

Under Settings you enter the domain your sites live under. For anything but this machine, put a reverse proxy with HTTPS in front, or connect the family's proxy app, and set its address in the app (Settings, Installation, trusted proxies).

**Update:** get the new version of the repository and run `docker compose up -d --build` again. The database is brought up to date at the start.

**Backup:** everything worth keeping is in two volumes, `db` (the database) and `data` (the sites and the server's key file). Back up both.

## More

- What it is meant to become: [docs/SCOPE.md](docs/SCOPE.md)
- How it is built: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- Working on Pages: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)
- What went wrong once and how it is prevented: [docs/LESSONS.md](docs/LESSONS.md)
- What changed in each version: [CHANGELOG.md](CHANGELOG.md)
- The rules of the app family: [base/RULES.md](base/RULES.md)
