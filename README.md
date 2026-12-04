# LineLoom — Production Planning & TnA

ASP.NET Core 8 MVC + EF Core + SQL Server. Built from the "Complete Product Specification" and matched, screen by screen, to the
clickable prototype (`planning-tna-prototype`), whose formulas and screens were the behaviour reference.

## Run

```powershell
cd LineLoom
# create appsettings.Local.json (ignored by git, copied on publish):
# { "ConnectionStrings": { "LineLoom": "Server=<host>,<port>;Database=LineLoomDb;User Id=<user>;Password=<password>;TrustServerCertificate=True;" } }
dotnet run --launch-profile https      # https://localhost:7053
```

On start the app applies EF migrations and seeds roles, an `admin` user, the TnA step library and a few product types.
Sign in as **admin / LineLoom@2026** (override with `Seed:AdminPassword` before the first run) and **change that password**
under Employee List → Edit. The connection string lives in `appsettings.Local.json`, not in the repo.

Tests: `dotnet test LineLoom.Tests` — 38 unit tests (spec Test Plan cases TC-010…014, 011, 020…021, 030, 050…054, plus frozen-history
and re-flow tie-break rules). Three end-to-end suites drive the live app and database (~270 checks); they live outside the repo in the
session scratchpad and can be re-created from the test plan if needed.

## Screens (same menu and labels as the prototype)

| Section | Screens |
|---|---|
| Group Home | Planner Dashboard · Merchandiser Dashboard · Factories (row menu: Operators / Shift setup, Map Product Efficiency, Map UoM, Machine Availability Upload; Bulk Allocate) · Config Setup · Employee List (+ Teams) · Order Attributes · Learning Curve |
| TnA | TnA Templates (3-step wizard, copy, delete guard) · TnA Updates (Overdue / Today / Upcoming, request target change) · Approvals · TnA Board |
| Process Mapping | Orders (list, import, details incl. process map, OPLs, timeline, allocation, TnA) · Process Boards |
| Planning Board | Line Level Board · High Level Board |
| Outputs | Reports (5, view + Excel) · Analytics (BI placeholder + in-house KPIs) · Audit Log |
| Everywhere | AI copilot (floating button, suggested questions, text + voice) |

## What is real, and what is a placeholder (as in the prototype)

- **Real, backed by the database:** everything above except the items below. Actuals in Analytics come from produced quantities uploaded on orders.
- **Placeholders, exactly like the prototype:** Process Boards (needs a resource master per process, OR-11), the embedded BI dashboard (needs Metabase/Superset),
  and the Auto Plan solver (the settings are stored; the solver is PB-14).
- **Copilot** is rule-based and read-only (the prototype's approach): it answers about open orders, buyers, factories, orders at risk, overdue TnA, unplanned and
  unallocated orders from live data inside the user's scope. It sends nothing outside the system. An LLM text-to-SQL service can replace it later.

## Known gaps
- Forgot-password email (admins reset passwords from Employee List).
- Live "plan changed" push to other open boards (WebSocket): today a stale save gets a 409 and the board refreshes.
- Per-step "people in charge" assignment and inline step edit on an order's TnA (TN-10).
- Visual match: structure, labels and behaviour follow the prototype; colours and spacing were not compared pixel by pixel.
- Passwords use ASP.NET Identity's PBKDF2 hasher (spec says bcrypt/argon2). "Today" uses Sri Lanka time for all users.

## Decisions where the spec was open
- Import is all-or-nothing (any bad row → nothing saved, all errors listed); re-import upserts on `BUYER:STYLE:PO:COLOR`.
- A non-admin user must have buyers and/or factories assigned to see anything; empty assignment = nothing visible.
- Approvals: a requester cannot approve their own request (admins excepted); rejecting needs a comment; a decided request is final.
- TnA anchor = earliest PO order date; target = anchor + cumulative durations of the pre-requisite chain.
- Line capacity per day: line-calendar override → factory weekly shift hours → line default. No weekly pattern saved → Mon–Sat.
- Changes to efficiency, hours and workforce apply from tomorrow; days already worked are frozen history.
- On a start-date tie the strip already on the line keeps its slot; the dropped/moved strip goes behind it.
- A strip already in production cannot be moved, shifted, merged or JIT'd; split off or unload the remainder instead.
- Snapshots are taken automatically once a day (first check after midnight) and on demand; the snapshot report shows the plan exactly as stored.
- Audit log is append-only (DB trigger). Tenant isolation via EF global filter; never use `Find`.

## Structure
`Domain/` entities, pure rules, `PlanEngine` · `Data/` DbContext, migrations, seeder · `Services/` import, TnA, planning, insights, reports, copilot, snapshots, audit ·
`Controllers/` (MVC pages + JSON API under `/api/v1`) · `Views/` · `wwwroot/js/` (`board.js`, `copilot.js`).
