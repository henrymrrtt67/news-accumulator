# Deploying Bullpen on Oracle Cloud (Always Free)

One small Linux server runs two containers: Bullpen, and Caddy in front of it for HTTPS. Caddy gets free Let's
Encrypt certificates and renews them by itself. Everything lives in [`deploy/`](../deploy):

| File | What it is |
|---|---|
| `docker-compose.yml` | The app and Caddy. The app's port isn't published; only Caddy (ports 80 and 443) is reachable. |
| `Caddyfile` | Caddy's config: your domain → the app. |
| `.env.example` | Template for `deploy/.env`: domain, admin account, Stripe keys. |
| `backup.sh` | Nightly backup of the data volume (both databases and the sign-in keys), keeping 14. |

Allow about an hour the first time. Oracle's free tier terms change from time to time; check the current limits
when you sign up.

## 1. Create the Oracle Cloud account

1. Sign up at <https://www.oracle.com/cloud/free/>. A card is needed to verify you; Always Free resources aren't
   charged.
2. Choose **Australia East (Sydney)** as the home region (or Australia Southeast, Melbourne). The home region can't
   be changed later.
3. Optional but recommended once you're in: **upgrade to Pay As You Go** (Billing → Upgrade). You still pay nothing
   while you stay within the Always Free limits, but Oracle stops reclaiming "idle" free servers (a server this
   quiet can look idle) and you're less likely to hit "out of capacity". Add a budget alert of $1 (Billing → Budgets)
   so you hear about any charge.

## 2. Create the server

On your PC, make an SSH key if you don't have one (PowerShell):

```powershell
ssh-keygen -t ed25519 -f $HOME\.ssh\oracle_bullpen
```

In the Oracle console: **Compute → Instances → Create instance**.

- **Image**: Canonical Ubuntu 24.04.
- **Shape**: Ampere → `VM.Standard.A1.Flex`, 2 OCPUs and 12 GB memory (the free allowance is 4 OCPUs and 24 GB in
  total). If it says "out of capacity", try another availability domain, try again later, or use 1 OCPU / 6 GB.
- **Networking**: create a new virtual cloud network with a public subnet, and tick **Assign a public IPv4 address**.
- **SSH keys**: upload `oracle_bullpen.pub`.
- Create it, and note its **public IP address**.

## 3. Open ports 80 and 443

Two firewalls need opening.

**Oracle's network firewall**: Instance → Subnet → Security list → **Add ingress rules**:

| Source CIDR | Protocol | Destination port |
|---|---|---|
| 0.0.0.0/0 | TCP | 80 |
| 0.0.0.0/0 | TCP | 443 |
| 0.0.0.0/0 | UDP | 443 |

**The server's own firewall** (Oracle's Ubuntu images block everything but SSH). Connect, then run:

```powershell
ssh -i $HOME\.ssh\oracle_bullpen ubuntu@<public IP>
```

```bash
sudo iptables -I INPUT 1 -p tcp -m multiport --dports 80,443 -j ACCEPT
sudo iptables -I INPUT 1 -p udp --dport 443 -j ACCEPT
sudo netfilter-persistent save
```

## 4. Point a domain at the server

Free: sign in at <https://www.duckdns.org>, create a subdomain (e.g. `bullpen` → `bullpen.duckdns.org`) and set its
IP to the server's public IP.

Or, with your own domain (e.g. a `.com.au`), add an **A record** pointing at the server's IP.

Wait until `nslookup <your domain>` on your PC shows the server's IP before step 7; Caddy needs it to get the
certificate.

## 5. Install Docker

On the server:

```bash
sudo apt update && sudo apt upgrade -y
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker ubuntu
exit
```

Connect again (so the `docker` group applies) and check with `docker run --rm hello-world`.

Ubuntu installs security updates automatically (unattended-upgrades). Reboot occasionally with `sudo reboot`; the
containers start again by themselves.

### If the server runs Oracle Linux instead (log in as `opc`)

Oracle's default image is Oracle Linux. It works the same; these replace steps 3 (server firewall) and 5:

```bash
# Server firewall
sudo firewall-cmd --permanent --add-service=http
sudo firewall-cmd --permanent --add-service=https
sudo firewall-cmd --permanent --add-port=443/udp
sudo firewall-cmd --reload

# Docker (Oracle Linux ships Podman, which clashes with Docker)
sudo dnf remove -y podman buildah runc 2>/dev/null || true
sudo dnf install -y dnf-plugins-core git
sudo dnf config-manager --add-repo https://download.docker.com/linux/centos/docker-ce.repo
sudo dnf install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
sudo systemctl enable --now docker
sudo usermod -aG docker opc
exit
```

Connect again and check with `docker run --rm hello-world`. Security updates: `sudo dnf install -y dnf-automatic`
then `sudo systemctl enable --now dnf-automatic-install.timer`. Everywhere below, read `/home/opc` for
`/home/ubuntu`. The compose file and backup script already carry the SELinux labels (`:z`) Oracle Linux needs.

## 6. Get the code (private repository)

The repository is private, so give the server a read-only **deploy key**:

```bash
ssh-keygen -t ed25519 -f ~/.ssh/bullpen_deploy -N ""
cat ~/.ssh/bullpen_deploy.pub
```

On GitHub: repository → **Settings → Deploy keys → Add deploy key**, paste it, and leave **Allow write access**
unticked. Then on the server:

```bash
cat >> ~/.ssh/config <<'EOF'
Host github.com
  IdentityFile ~/.ssh/bullpen_deploy
EOF
git clone git@github.com:henrymrrtt67/news-accumulator.git
```

## 7. Configure and start

```bash
cd ~/news-accumulator/deploy
cp .env.example .env
chmod 600 .env
nano .env        # SITE_DOMAIN, ADMIN_EMAIL, ADMIN_INITIAL_PASSWORD (10+ characters); Stripe can wait
docker compose up -d --build
```

The first build takes a few minutes. Watch it start with `docker compose logs -f` (Ctrl+C to stop watching): Caddy
logs "certificate obtained successfully", and the app polls the feeds for about 20 seconds.

Open `https://<your domain>`, sign in with the admin email and password, and **change the password** from the
account page. Then delete the `ADMIN_INITIAL_PASSWORD` value from `.env` (it's only used to create the account).

## 8. Stripe (when you're ready)

1. Set up the prices, lookup keys and customer portal as in the README's [Subscriptions](../README.md#subscriptions)
   section.
2. Add a webhook endpoint: `https://<your domain>/stripe/webhook`, with the six events listed in the README.
3. Put `STRIPE_SECRET_KEY` and `STRIPE_WEBHOOK_SECRET` in `deploy/.env`, then `docker compose up -d` (restarts the app
   with them).

Start with test keys (`sk_test_…`) and the test card 4242 4242 4242 4242, then switch both to live keys.

## 9. Backups

Nightly at 3:15 am server time:

```bash
crontab -e
# add this line:
15 3 * * * bash $HOME/news-accumulator/deploy/backup.sh >> $HOME/bullpen-backup.log 2>&1
```

Backups go to `~/bullpen-backups` (the last 14 kept). The app stops for a few seconds during each one. The accounts
database is what matters: the news refills itself from the feeds.

### Off-site copies (Oracle Object Storage)

Backups on the server are lost with the server, so `backup.sh` also copies each one to a private Object Storage bucket
(free up to 20 GB). The server signs in as itself (an *instance principal*), so no keys are stored on it, and it's
only allowed to **add** backups: it can't delete or overwrite them, so a compromised server can't wipe them. The
bucket deletes copies after 30 days.

In the Oracle console:

1. **The bucket**: Storage → Object Storage → Buckets → **Create bucket**. Name it `bullpen-backups`, leave it
   **Private** with the default Standard tier. On the bucket's page note the **Namespace**.
2. **Delete old copies**: in the bucket, **Lifecycle policy rules → Create rule**: delete objects older than 30 days.
3. **Name the server**: Compute → Instances → your instance → copy its **OCID**. Then Identity & Security →
   Domains → Default → **Dynamic groups → Create dynamic group**, named `bullpen-server`, with the rule
   `instance.id = '<the instance OCID>'`.
4. **The permissions**: Identity & Security → **Policies** → in the root compartment → **Create policy**, named
   `bullpen-backups`, with the manual editor:

   ```text
   Allow dynamic-group bullpen-server to manage objects in tenancy where all {target.bucket.name='bullpen-backups', any {request.permission='OBJECT_CREATE', request.permission='OBJECT_INSPECT'}}
   Allow service objectstorage-ap-sydney-1 to manage object-family in tenancy
   ```

   The second line lets the lifecycle rule delete old copies; use `objectstorage-ap-melbourne-1` if your home region
   is Melbourne. If Oracle rejects `dynamic-group bullpen-server`, write `dynamic-group 'Default'/'bullpen-server'`.
5. **The compartment OCID**: Identity & Security → Compartments → the compartment holding the bucket (usually the
   root, named after your tenancy) → copy its OCID.

Then add to `deploy/.env` on the server (none of these are secrets):

```text
BACKUP_BUCKET=bullpen-backups
BACKUP_NAMESPACE=<the namespace from step 1>
BACKUP_COMPARTMENT=<the compartment OCID from step 5>
BACKUP_REGION=ap-sydney-1
```

Test it (permissions can take a few minutes to apply after creating them):

```bash
bash ~/news-accumulator/deploy/backup.sh
```

It should end "Copied off-site to bullpen-backups/bullpen-<date>.tar.gz", and the file shows in the bucket. Check the
nightly runs worked now and then: `tail ~/bullpen-backup.log`.

These copies are still in your Oracle account. For a copy outside it, download one from the bucket (or from the
server: `scp -i $HOME\.ssh\oracle_bullpen "opc@<public IP>:bullpen-backups/*" C:\Users\henry\Documents\bullpen-backups\`)
every so often.

**Restore** a backup:

```bash
cd ~/news-accumulator/deploy
docker compose stop app
docker run --rm -v bullpen_news-db:/data -v ~/bullpen-backups:/backup alpine \
  sh -c "rm -rf /data/* && tar xzf /backup/bullpen-<date>.tar.gz -C /data"
docker compose start app
```

To restore an off-site copy, download it from the bucket (the object's **⋮ → Download**), copy it to
`~/bullpen-backups` on the server with `scp`, and restore it as above.

## 10. Updating

Once the automatic deploys below are set up, pushing to `main` is all it takes. By hand, on the server:

```bash
bash ~/news-accumulator/deploy/deploy.sh "$(git -C ~/news-accumulator ls-remote origin main | cut -f1)"
```

Sign-ins and accounts survive updates (they're in the `bullpen_news-db` volume).

## 11. Automatic deploys (GitHub Actions)

[`.github/workflows/deploy.yml`](../.github/workflows/deploy.yml) runs the tests on every push and pull request. When
a push to `main` passes, it connects to the server over SSH and runs [`deploy/deploy.sh`](../deploy/deploy.sh) for
that commit. The script fast-forwards the checkout, rebuilds the app while the old one keeps serving, and checks the
new one answers. If it doesn't answer within 90 seconds, the script puts the previous build back and the workflow
fails. Pushes that only touch Markdown, `docs/` or `scripts/` don't deploy.

The SSH key GitHub uses can only run that script: the server's `authorized_keys` forces the command, so a leaked
key can deploy a commit from `main` and do nothing else.

**1. Make the key** on your PC (PowerShell, no passphrase):

```powershell
ssh-keygen -t ed25519 -f $HOME\.ssh\bullpen_actions -N '""' -C github-actions-deploy
Get-Content $HOME\.ssh\bullpen_actions.pub
```

**2. Allow it on the server, for deploys only.** Add one line to `~/.ssh/authorized_keys`, replacing the key
part with the `.pub` contents (and `/home/ubuntu` with `/home/opc` on Oracle Linux):

```text
restrict,command="bash /home/ubuntu/news-accumulator/deploy/deploy.sh" ssh-ed25519 AAAA... github-actions-deploy
```

Then print the server's host key line for GitHub, so the workflow knows it's talking to your server:

```bash
echo "<public IP or domain> $(cat /etc/ssh/ssh_host_ed25519_key.pub | cut -d' ' -f1,2)"
```

Use whichever address you'll put in `DEPLOY_HOST`. If the domain is behind a proxy such as Cloudflare, use the IP.

**3. Add the secrets** on GitHub: repository → **Settings → Secrets and variables → Actions**:

| Secret | Value |
|---|---|
| `DEPLOY_HOST` | The server's public IP (or domain) |
| `DEPLOY_USER` | `ubuntu` (or `opc`). Optional: defaults to `ubuntu` |
| `DEPLOY_SSH_KEY` | The whole contents of `bullpen_actions` (the private key, not `.pub`) |
| `DEPLOY_KNOWN_HOSTS` | The line printed in step 2 |

Optionally add a **variable** (Variables tab) `SITE_URL` = `https://<your domain>`: the workflow then checks the
public site loads after each deploy.

Once the secret is saved, delete the private key from your PC: `Remove-Item $HOME\.ssh\bullpen_actions`.

**4. Try it**: Actions → **Test and deploy** → **Run workflow** on `main`. The deploy step's log shows the build and
"Deployed <commit>".

Deploys run in the `production` environment, which shows the deploy history on the repository's front page. To
approve each deploy before it runs, add yourself as a required reviewer under **Settings → Environments →
production**.

Rolling back a bad change: `git revert` it and push. For an emergency rollback without a push, run `deploy.sh` by
hand on the server (step 10) with an earlier commit after `git -C ~/news-accumulator reset --keep <commit>`.

## Troubleshooting

- **The site doesn't load, or Caddy can't get a certificate**: check the domain points at the server
  (`nslookup`), both firewalls in step 3 are open, and look at `docker compose logs caddy`.
- **The app won't start**: `docker compose logs app`. A bad setting is reported at startup.
- **Out of disk**: `docker system df`, then `docker image prune -a` to remove old images.
- **The server was reclaimed or deleted**: create a new one, repeat the steps, and restore the latest backup you
  copied off it.
