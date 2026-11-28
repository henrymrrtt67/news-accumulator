# Bullpen

An Australian news aggregator that groups articles about the same event across outlets and tags each one by
**who owns the outlet**. For every story you can see which media groups covered it, and which didn't.

Proof of concept, built with ASP.NET Core MVC (.NET 10), EF Core + SQLite, and public RSS/Atom feeds.

## Running it

```powershell
cd src/NewsAccumulator.Web
dotnet run
```

Open http://localhost:5062. On first start the app polls every feed (about 20 seconds), then polls again every
15 minutes. The news database is created at `src/NewsAccumulator.Web/db/news.db`; delete `news.db*` to start
fresh. The same folder holds `accounts.db` (readers' accounts) and `keys/` (sign-in keys): don't delete those
unless you mean to remove every account.

The news is free; subscribers get extra features (see [Subscriptions](#subscriptions)). For local work, create an
administrator account, which has every feature, by setting `Admin__Email` and `Admin__InitialPassword` before
`dotnet run`.

Tests:

```powershell
dotnet test
```

Docker:

```powershell
docker build -t news-accumulator .
docker run -d -p 8080:8080 -v news-db:/app/db --name news-accumulator `
  -e Admin__Email=you@example.com -e Admin__InitialPassword=<a long password> `
  -e Subscriptions__StripeSecretKey=sk_test_... -e Subscriptions__StripeWebhookSecret=whsec_... `
  news-accumulator
```

Without the Stripe variables the site runs, and readers can register, but can't subscribe yet.

**Hosting**: [docs/deploy-oracle.md](docs/deploy-oracle.md) sets it up for free on an Oracle Cloud Always Free server,
with Caddy in front for HTTPS (`deploy/docker-compose.yml`). Behind a reverse proxy, set `ForwardedHeaders__Enabled=true`
so the app sees the visitor's https.

## Subscriptions

Freemium. The news is free for everyone, with no account: the front page, stories, 48-hour search, Who owns what,
owner profiles and the coverage-gaps overview. Subscribers (and administrators) also get features built only from
Bullpen's own analysis, which keeps the paid part clear of the publishers' feed terms
([docs/feed-terms.md](docs/feed-terms.md)):

| Feature | Free | Subscribers |
|---|---|---|
| Coverage-gap reports (`/gaps/{owner}`: widely covered stories, carried by 3+ owners, that the owner didn't run) | Counts and the top 3 | Every gap |
| Owner filter and "only these owners" | Not applied; a notice explains | Yes |
| Headline search | Last 48 hours (7 days for slow outlets), plus a count of older matches | Also every matching headline from the last 14 days (`Stories:ArchiveDays`) |

Subscriber features are checked through `PremiumAccess`, which uses the same rule as everywhere else
(`SubscriptionAccess.HasAccess`).

**Not on sale yet:** while `Subscriptions:Open` is `false` (the default; `SUBSCRIPTIONS_OPEN` in `deploy/.env`), the
subscriber features are free for everyone, no page shows a plan, price or "Subscribe" link, `/pricing` says
subscriptions aren't open, and checkout is refused even with Stripe keys set. Set it to `true` to start selling.

| Plan | Price (AUD) | Renews |
|---|---|---|
| 2 weeks (`fortnight`) | $2 | every 2 weeks |
| 1 month (`month`) | $3 | every month |
| 6 months (`halfyear`) | $16 | every 6 months |
| 1 year (`year`) | $30 | every year |

Plans renew automatically until the reader cancels (from their account page, which opens Stripe's customer portal).
After cancelling they keep the subscriber features until the end of the period they've paid for.

**How it fits together**

- Accounts use ASP.NET Core Identity in `db/accounts.db`. Passwords need at least 10 characters.
- Payment is by Stripe Checkout (Stripe's hosted page): card details never reach the app.
- Stripe tells the app about payments, renewals, cancellations and failed payments through a webhook
  (`POST /stripe/webhook`, signature checked). The app then fetches the subscription's latest state and saves it.
- Subscriber features are checked against the account on every request (`SubscriptionAccess.HasAccess`), so they stop the moment the
  paid period ends, even for someone already signed in. A renewing subscription gets 2 hours' leeway
  (`Subscriptions:RenewalLeewayHours`) for Stripe to renew it; a failed renewal keeps access for 3 days
  (`PastDueGraceDays`) while Stripe retries the card.
- **Expiry check**: every hour (`ExpiryCheckMinutes`) `SubscriptionExpiryService` finds readers still marked as
  subscribed whose time has run out, asks Stripe once more (in case a renewal webhook was missed), and marks the rest
  Expired.
- **Administrator**: set `Admin__Email` and `Admin__InitialPassword`; the account is created on first start (sign in
  and change the password from the account page). The admin can read everything without a subscription and has
  `/admin`: every account and its subscription, giving or removing free days, setting a temporary password, and
  making other accounts admins. An existing account with the admin email is never promoted automatically, since
  emails aren't verified.
- There's no "forgot password" email yet (it needs an email service). Readers ask, and the admin sets a temporary
  password.

**Setting up Stripe** (test mode first; repeat in live mode when ready):

1. In the Stripe dashboard, create a product "Bullpen subscription" with four recurring AUD prices matching the table
   above. Give each price a **lookup key**: `bullpen_fortnight`, `bullpen_month`, `bullpen_halfyear`, `bullpen_year`.
   That's how the app finds them; the prices shown on the pricing page come from `appsettings.json`, so keep the two
   in step.
2. Turn on the customer portal (Settings → Billing → Customer portal), allowing cancelling and switching between the
   four prices.
3. Add a webhook endpoint `https://<your site>/stripe/webhook` for the events `checkout.session.completed`,
   `customer.subscription.created`, `customer.subscription.updated`, `customer.subscription.deleted`, `invoice.paid`
   and `invoice.payment_failed`. Copy its signing secret.
4. Run with `Subscriptions__StripeSecretKey` and `Subscriptions__StripeWebhookSecret` set (environment variables only;
   never commit them).

For local testing, the Stripe CLI forwards webhooks to your machine and prints a signing secret to use:

```powershell
stripe listen --forward-to localhost:8080/stripe/webhook
```

Pay with the test card `4242 4242 4242 4242` (any future date, any CVC). Stripe's test clocks let you move a
subscription past its renewal date to try renewals, failed payments and expiry.

Deploy behind HTTPS: sign-in cookies are marked secure whenever the request is.

### Windows package for testers

```powershell
powershell -ExecutionPolicy Bypass -File scripts\package-windows.ps1
```

Builds `dist\Bullpen-windows-<date>.zip`: a self-contained `Bullpen.exe` (app, .NET runtime and
SQLite in one file, nothing to install), its web files and a "How to run.txt". Testers unzip it and double-click the
exe; their browser opens at http://localhost:5080 and the app keeps its own database in a `db` folder beside it.
The build isn't signed, so Windows SmartScreen asks them to click "More info" then "Run anyway". The tester-only
settings (port, open the browser) live in the package's `appsettings.Production.json`, so `dotnet run` and Docker
are unaffected.

### Fonts

Headlines use **Trade Gothic** where it's available, otherwise the free Google font **Archivo** (`--headline` in
`wwwroot/css/site.css`). Story meta lines, outlet names and summaries use **Open Sans** (`--meta`); the rest of the
UI uses Inter.

Trade Gothic is a commercial font (Linotype/Monotype), so the site only shows it to people who have it installed,
until you add licensed web-font files. With a web licence, put the `.woff2` files in `wwwroot/fonts/` and add
`@font-face` rules at the top of `site.css`, e.g.

```css
@font-face { font-family: "Trade Gothic Next"; src: url("/fonts/TradeGothicNext-Bold.woff2") format("woff2"); font-weight: 700; font-display: swap; }
```

No other change is needed: `--headline` already asks for "Trade Gothic Next" first.

## How it fits together

| Piece | File | What it does |
|---|---|---|
| Source catalogue | `sources.json` | Owner groups (name, type, colour) and the feeds belonging to each |
| Feed parser | `Services/FeedParser.cs` | Tolerant RSS 2.0 / RSS 1.0 / Atom parser; handles AU time zones and wrong weekdays |
| Poller | `Services/FeedPollingService.cs` | Background service: fetches feeds in parallel, stores new articles, prunes after 14 days |
| Clusterer | `Services/StoryClusterer.cs` | Groups articles into stories (see below) |
| Categoriser | `Services/Categoriser.cs` | Sorts articles into Local News, World News, Business or Sport from feed tags, URL sections, outlet and headline keywords; a story takes its articles' majority |
| Sport classifier | `Services/SportClassifier.cs` | Splits Sport into Football (Australian rules at every level, incl. local leagues like the NTFA, VFL, Ovens and Murray), Soccer, Rugby League, Rugby Union, NFL, Premier League, Cricket and Other (`?sub=`), from feed tags, URL sections and team/competition names. "Footy"/"football" are read by the outlet's state: Australian rules in VIC/SA/WA/TAS/NT, rugby league ("footy") in NSW/QLD. Nicknames shared between codes (Bulldogs, Tigers, Eagles, Lions, Storm, Broncos, Hawks) are deliberately not used |
| Business classifier | `Services/BusinessClassifier.cs` | Splits Business into Banking, Finance & Insurance; Tech; Energy, Environment & Agriculture; Manufacturing, Construction & Logistics; Healthcare & Pharmaceuticals; Media, Advertising & Marketing; Retail; Economy; and Other (property, tourism, hospitality…), from ABC topic tags, AFR-style URL sections and company/industry names |
| Sub-tabs | `Services/SubCategories.cs` | One `?sub=` mechanism for every category's sub-tabs (Sport codes, Business sectors); `?sport=` still works for old links |
| Story service | `Services/StoryService.cs` | Builds and caches stories for the last 48 h; rebuilt after each poll |
| Headline search | `Services/HeadlineSearch.cs` | `?q=` on the front page: every term must start a word in one of the story's headlines (case, accents and curly quotes ignored; "quoted phrases" supported) |
| Controllers | `Controllers/` | `/` stories (filter by any number of owners: `?owner=nine,acm`, with `&exclusive=true` for stories only those owners covered), `/story/{id}` side-by-side comparison, `/sources` ownership, `/owners/{key}` owner profiles, `/about` |

Settings (`appsettings.json`): `Polling:IntervalMinutes`, `Polling:RetentionDays`, `Stories:WindowHours`.

### Adding a source

Add an entry to `sources.json` with an `Owner` key from the `Owners` list and restart. Every source must say
where it is relevant: either `"Location": "Nationwide"` with no `States`, or the area it serves plus its state codes,
e.g. `"Location": "Bendigo & central Victoria", "States": ["VIC"]`. The app checks this on startup and refuses to
run (listing each problem) if a source fails, and a test checks the real file too. The front page's Location filter
shows stories covered by at least one outlet relevant to the chosen state, or by a nationwide outlet. The "Local outlets only"
checkbox (`?local=true`) hides stories that only nationwide outlets covered, leaving those reported by at least
one outlet with a specific area (regional papers and the city mastheads). Local outlets also
need their home town's `"Latitude"` and `"Longitude"` (nationwide ones have none); these drive "near me". Set `"Paywalled": true` if
most of the outlet's stories need a subscription (check the `isAccessibleForFree` flag in an article page's
markup). Subscriber only outlets get a padlock marker on story cards, story pages and the Sources page. To keep a source visible
on the ownership page without polling it, set `"Enabled": false` and a `"Note"`. For an outlet that publishes only a few
pieces a week, set `"WindowHours": 168` so its stories stay for 7 days instead of the default 48 hours
(`Stories:WindowHours`); it can't exceed the retention period. Currently: Red Flag, Crikey, RenewEconomy, The
Mandarin, InnovationAus and Port Macquarie News (about 2 stories a day or fewer).

### Near me

On page load the browser is asked for the reader's location (browsers only allow this on https or localhost).
If it's found, local news is promoted; if not (blocked, unsupported, or plain http), the feed keeps its usual
order unless the reader picks an area on the map. A picked area or "Turn off" is remembered and never
overridden by detection; a detected location is refreshed once per browser session, and dropped if location
access is later blocked. The point is rounded to 0.1° (about 10 km) and kept only in a cookie for this site
(`near` = `auto:lat:lon`, `manual:lat:lon` or `off`, 30 days); nothing is logged or stored on the server. Stories are then reordered, not
filtered: those covered by an outlet based within 150 km come first (closest outlet first), then those covered
by an outlet in the reader's state (taken from the nearest outlet within 300 km), then everything else in the
usual order. Limitation: ACM papers share network-wide stories, so a story can be labelled "Near you" because
your local paper ran it, even if it happened elsewhere.

**Area map.** The front page has a map of Australia for picking an area: click a state (or its button in the
list) to zoom in, then click one of the dots or the area names beside the map; "← Australia" or Escape zooms back
out. The areas are the `Location`s of local outlets with coordinates, so a new regional paper appears on the map
automatically; one serving two states (e.g. Albury–Wodonga) is listed under both. Without JavaScript, each state's
areas are listed as links instead. The state outlines in `Views/Shared/_AustraliaMapPaths.cshtml` are generated
from Natural Earth's 1:50m states (public domain) by `node scripts/build-au-map.mjs`; its projection must match
`Services/MapProjection.cs`, which a test checks.

### Daily ownership check

`Services/OwnershipCheck.cs` runs once a day at 04:00 Sydney time (`OwnershipCheck` in `appsettings.json`:
`RunAt`, `TimeZone`, `Enabled`), and a few minutes after startup if the last run is more than a day old. For every
source in `sources.json`, including disabled ones, it loads the outlet's home page (or its `SiteUrl`) and records:

- **Confirmed:** the page carries the owner's `OwnershipMarkers` (set per owner group in `sources.json`, e.g. ACM's
  `austcommunitymedia`; independents set their own on the source, e.g. Crikey's `Private Media`).
- **Changed?:** the owner's markers are gone and another owner's are there instead (probably sold).
- **Unconfirmed:** neither owner's markers are found; the site's copyright line is recorded to show who it names.
- **Site moved:** the site now redirects to another domain (a merged or sold paper).
- **Can't check:** the site refused or failed (News Corp blocks automated requests).

Results are kept in `ownership-checks.json` next to the database (so in Docker, in the `news-db` volume). The
Sources page shows each outlet's result (✓ when confirmed; hover for detail) and lists anything that needs review;
the same items are logged as warnings. The check only reports: nothing in `sources.json` changes automatically.

### Owner profiles

Each owner group (except the catch-all Independent, `"Profile": false`) has a page at `/owners/{key}` listing every
outlet it owns, its coverage stats and recent stories. `About` holds the organisation's description of itself,
quoted word for word from `AboutSource` (checked against the page, 22 Nov 2026); never paraphrase into it. If no
self-description could be retrieved (currently News Corp Australia, Guardian Media Group and Socialist Alternative),
leave `About` empty and the profile shows `Description`, labelled as our own summary.

### How stories are grouped

Two articles are treated as the same story when, within 36 hours of each other, their headlines share at least
two distinctive terms (rarity is measured with IDF across the current window) and those terms make up at least
a third of the shorter headline. Frequently recurring word pairs ("Black Friday", "AFLW preliminary final")
count as a single term, and dates are ignored. Matches are merged strongest first, and two groups only merge
if at least half of their members match each other directly (average linkage). This stops A~B~C chains
joining unrelated stories A and C.

Syndicated copies (the same headline, of three or more content words, within 36 hours) are always one story,
however many papers ran it: an ACM network story can appear in 40+ regional papers. Rarity and recurring phrases
are measured over distinct headlines, so heavy syndication doesn't make a story's own words look common and stop
other outlets' differently worded versions from joining it. On the story page, each owner's copies of one headline are
shown once: the outlet closest to the reader (near me) in full, then up to four more, and "Show N more" for the
rest, with a note of how many outlets ran it (`Services/SyndicatedHeadlines.cs`).

## Current state (first live run, 21 Nov 2026)

- **24 feeds, 8 owner groups, all polling successfully.** About 625 articles in a 48-hour window.
- **Regional papers added 22 Nov 2026** (34 feeds in total): nine ACM regional dailies across regional NSW, VIC and
  TAS, plus The West's regional feed (Geraldton Guardian, Kalgoorlie Miner, Albany Advertiser, South Western
  Times). Only one of ACM's Central West papers is included, because Bathurst, Orange and Dubbo share most of their
  headlines. ACM regional feeds without fresh stories (Katherine Times, North West Star, Cootamundra Herald) and
  News Corp's regionals (Geelong Advertiser, Cairns Post, NT News; disabled) aren't polled. The regional QLD and SA
  papers tried (Cairns Post, Mackay Daily Mercury, Port Lincoln Times) had no working feed.
- **Red Flag added 22 Nov 2026** (35 feeds) under a new owner group, Socialist Alternative (a political
  organisation), rather than Independent, so its party affiliation is visible. It publishes a few pieces a week.
- **50 more regional papers added 24 Nov 2026** (91 feeds, 85 polled): 39 ACM papers across regional NSW plus
  the North West Star (Mount Isa), Katherine Times and Mandurah Mail, and 11 of Seven West's WA regional papers
  from their own sections on thewest.com.au (Broome Advertiser, Pilbara News, Midwest Times…). 28 of them publish
  about two stories a day or fewer and keep theirs for 7 days. Left out: papers with no stories since October
  (Cootamundra Herald, Eastern Riverina Chronicle, Harden Express), Bunbury Mail (the same feed as Mandurah
  Mail), and outer-metro titles (St George & Sutherland Shire Leader, Redland City Bulletin). See
  `docs/regional-newspapers.md` for the full research.
- **News Corp Australia is missing.** news.com.au, The Australian, News24 (formerly Sky News Australia, renamed July 2026) and the capital-city tabloids all
  block automated feed readers (HTTP 403 or an empty feed). They're listed as disabled so the gap is visible.
  Covering them would need a licensing arrangement or a commercial news API.
- **No feeds found** for 9News, The New Daily or The Saturday Paper.

### Known limitations

- **Grouping errors.** Generic crime phrasing can merge unrelated incidents (e.g. two different shopping-centre
  stabbings, or two "teenage boy charged" stories), and the same event is sometimes split into two stories.
  The next step up is sentence embeddings for headline similarity, used together with the current rules.
- **Syndication inflates outlet counts.** Nine's SMH, The Age, Brisbane Times and WAtoday often run the same
  article, and so do The West and PerthNow. ACM's regional mastheads also share a few network-wide stories
  a day. Ownership-group counts are unaffected.
- **Share-of-coverage figures reflect feed size.** Seven West's feeds list 100 items and Nine's list 20, so raw
  article counts favour Seven West. ACM now has 52 feeds, so its raw article count is inflated too.
- **Removed articles aren't detected.** If a publisher pulls a story (e.g. for a suppression order), it stays
  here until it ages out. Before launch this needs a takedown process, or a re-check of each article's URL.
- Schema is created with `EnsureCreated()`. Switch to EF Core migrations before changing the model.

## Legal approach

Only headlines, short excerpts from the publisher's own feed and links back are shown. No full text and no
copied images. See the earlier notes on Australian copyright (fair dealing), defamation and suppression orders
before adding comments, images or summaries.
