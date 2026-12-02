# CommissionCalc

A sales commission calculator. Sales reps are paid on commission plans, with tiers by monthly sales. Won
deals are recorded with their amount, close date and a split between reps. Each month is calculated by a
run that produces a statement per rep. A month can be run again as often as needed until it is locked.
Refunds on deals from a locked month create clawbacks in the month of the refund.

Backend only: a TypeScript HTTP API on Node.js with Fastify, Drizzle ORM and SQLite
(better-sqlite3), split into domain, application, infrastructure and api layers, with Vitest
unit and integration tests.

## How commission is worked out

**Sales.** A rep's sales for a month are their share of every booked deal that closed in that month.

- A deal is split between one to five reps, with shares that add up to exactly 100%.
- Each share is rounded to the cent, and the last rep in the split takes what rounding leaves over, so
  the parts always add up to the deal.

**Tiers.** The rep's plan for the month turns their sales into commission. A plan has up to ten tiers,
each a rate that applies from an amount of monthly sales. The first tier starts at 0, and a higher tier
never pays a lower rate. There are two methods:

- **Marginal**: each part of the sales earns the rate of the tier it falls in, like tax bands. With 3% to
  20,000, 5% to 50,000 and 8% above, sales of 62,000 earn 600 + 1,500 + 960 = 3,060.
- **Retroactive**: all of the month's sales earn the rate of the highest tier reached. With 4% below
  30,000, 6% below 60,000 and 9% from 60,000, sales of 57,000 earn 6% of 57,000 = 3,420.

A tier with a 0% rate sets a threshold below which nothing is paid. Each tier's commission is rounded to
the cent.

**The plan for a month.** A plan is assigned to a rep from a month onwards, and stays until a later
assignment takes over. This is how a rep is promoted, or moved off a plan that is being retired.

**Refunds** are handled according to the state of the deal's month:

- **Before the deal's month is locked**, a refund lowers the amount commission is paid on. The month is
  marked as needing another run, which pays the reps on what is left of the deal.
- **After the deal's month is locked**, its statements are final. The refund creates a **clawback** for
  each rep in the split, in the month of the refund. The rep gives back their part of the refund at the
  **effective rate** on their locked statement for the deal's month, that is their commission divided by
  their sales. For example, a rep who earned 1,400 on 36,000 (3.89%) and whose 60% share of a 5,000
  refund is 3,000 gives back 116.70.
- A rep whose part comes to less than a cent gives nothing back.

**Statements.** Each rep's statement shows:

- the deals and shares credited;
- how much of their sales fell in each tier;
- the commission and effective rate;
- the clawbacks deducted, and the net payable.

The net is negative when a rep gives back more than they earned that month. A sentence sums it up, for
example:

```
Sales 24,000.00 from 1 deal; plan STD (Marginal): 3% on 20,000.00 + 5% on 4,000.00 = 800.00;
less clawbacks of 116.70 for D-1002; net 683.30.
```

## What is built

- **Commission plans**:
  - **Contents**: a code, a name, a method (marginal or retroactive) and tiers.
  - **Statuses**: `Draft → Active → Retired`. Any other status change is rejected with `409 Conflict`.
  - **Changes**: only a draft can change, so a statement always matches the plan it names. A plan is
    copied into a new draft to prepare a changed version.
  - **Assignment**: only an active plan can be assigned. Reps already on a retired plan keep it until
    they are assigned another.
  - **Checking a plan**: `GET /api/plans/{id}/calculate?sales=` shows what the plan pays on an amount of
    monthly sales, tier by tier.
- **Sales reps**:
  - A rep has a unique code and a plan history.
  - A rep can be deactivated when they leave. An inactive rep cannot be credited with new deals, but
    keeps their deals, statements and clawbacks.
  - A plan can be assigned from any month after the last locked one. Months that were calculated from
    then on are marked as needing another run.
- **Deals**: a unique reference, a description, an amount, a close date (today or earlier) and the split
  between reps.
  - Booking a deal opens its month if it was not open yet.
  - A deal can be changed, including moving it to another month, until it has refunds. It can also be
    voided, with a reason (`Booked → Voided`).
  - The deal's month, and the month it moves to, must not be locked.
- **Refunds**: an amount, up to what is left of the deal, dated between the close date and today. The
  response says how the refund was treated and lists the clawbacks it created.
- **Commission periods (the monthly run)**: `POST /api/periods/{yyyy-MM}/run` calculates a month that
  has started and writes a draft statement per rep. A statement is made for each rep who:
  - is credited with a deal in the month;
  - has a clawback in it;
  - or is active with a plan for it.

  Running a month again replaces the figures of the draft statements, and removes the statements of reps
  no longer in the month. The run is refused when a rep has deals in the month but no plan for it. Its
  statuses are `Open → Calculated → Locked`:

  - **Open**: the month has deals or clawbacks but has not been run.
  - **Calculated**: run at least once. A deal, refund, clawback or plan change touching the month marks
    it as needing another run.
  - **Locked**: final.

  A month can be locked when:
  - it is over;
  - its last run is up to date;
  - every earlier month is locked, because months are locked in order.

  Locking makes the statements final. After that, the month takes no new deals, changes, voids, refunds
  dated in it, plan assignments or runs.
- **Concurrency**: every write runs in one SQLite transaction that takes the write lock before it
  reads. A deal therefore cannot slip into a month between its last run and its lock, and refunds
  made at the same moment cannot return more than the deal. Every record also has a version number,
  and saving a stale copy returns `409 Conflict`.
- **Audit trail**: every insert, update and delete is written to an audit table in the same transaction.
  Each entry records:
  - the changed values, including deal splits, refunds and plan assignments;
  - the actor, from the `X-Actor` header;
  - the time.

  Status changes are summarised as "Status changed from X to Y". Entity types are the class names, such as
  `CommissionPeriod`, `CommissionStatement`, `Deal`, `DealSplit`, `Refund` and `Clawback`.
- **Domain events**, published after the transaction commits to any handler registered on the
  event dispatcher:
  - `PeriodCalculated`, with the run number and totals;
  - `PeriodLocked`;
  - `ClawbackCreated`.

  The server only logs them; they are the hook for the features below.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100). Each returns
  `items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and `hasNextPage`.
- **Seed data**, relative to the current month (M), covering each case above:
  - **Months**: M-3 and M-2 are locked, and M-2 was run twice around a refund recorded before its lock.
    M-1 is calculated but needs another run, because a deal was booked after its run. M is open.
  - **Plans**: a marginal plan, a retroactive plan, a retired plan still shown on locked statements, and
    a draft plan.
  - **Reps**: a rep promoted to another plan this month, a rep moved off the retired plan, a rep who has
    left and a new rep without a plan.
  - **Deals**: deals split between reps and a voided deal.
  - **Refunds**: refunds made before and after the deal's month was locked. The later ones create
    clawbacks in M-1 and M, one of them for the rep who has left.

## Not built yet

These are deliberately left for later. The domain events above and the design leave room for them; for
example:

- statements keep every line behind their figures;
- clawbacks record the rate they were taken at.

The features are:

- Quotas and accelerators
- Manager overrides
- Dispute workflow
- Payroll export: a negative net is shown on the statement as it is; recovering it is left to payroll
- Multi-currency: all amounts are in one currency

Authentication is also outside the current scope: the `X-Actor` header only labels audit entries and the
people who run and lock months, assign plans and record refunds.

## Requirements

- Node.js 22 or later, with npm

## Build, run and test

From the repository root:

```bash
npm install
npm run build
npm test
npm start
```

`npm test` runs the unit and integration tests; `npm run test:unit` and
`npm run test:integration` run one group, and `npm run typecheck` checks the types of the
source and the tests. `npm run dev` starts the API from the TypeScript sources without a build.

The API listens on `http://localhost:5087`. On start-up it applies the migrations in `drizzle/`
to a SQLite file named `commissioncalc.db` in the current folder, then loads the seed data if the
database is empty, with months relative to the current one. Delete the file to start over.

Settings are read from environment variables:

| Variable | Default | Meaning |
| --- | --- | --- |
| `PORT` | `5087` | Port to listen on |
| `HOST` | `127.0.0.1` | Address to listen on |
| `DATABASE_PATH` | `commissioncalc.db` | SQLite database file |
| `SEED_SAMPLE_DATA` | `true` | Load sample data into an empty database |
| `LOG_LEVEL` | `info` | Log level (`fatal`, `error`, `warn`, `info`, `debug`) |

To add a migration after changing `src/infrastructure/persistence/schema.ts`:

```bash
npm run db:generate
```

## Example requests

The ids refer to the seed data in a new database:

| Kind | Seed ids |
| --- | --- |
| Plans | 1 `STD` (marginal), 2 `SENIOR` (retroactive), 3 `LEGACY` (retired), 4 `STD-NEXT` (draft) |
| Reps | 1 to 6 are `R-001` to `R-006` |
| Deals | 1 to 18 are `D-1001` to `D-1018`; deal 12, `D-1012`, closed last month |

```bash
M=$(date +%Y-%m)
LAST=$(date -d "$(date +%Y-%m-01) -1 month" +%Y-%m)
NEXT=$(date -d "$(date +%Y-%m-01) +1 month" +%Y-%m)

# Where each month stands
curl http://localhost:5087/api/periods

# Last month changed after its run: locking is refused until it is run again
curl -X POST http://localhost:5087/api/periods/$LAST/lock -H "X-Actor: user1"
curl -X POST http://localhost:5087/api/periods/$LAST/run -H "X-Actor: user1"
curl -X POST http://localhost:5087/api/periods/$LAST/lock -H "X-Actor: user1"

# R-001's statement for last month: deals, tiers, clawbacks, net and summary
STATEMENT=$(curl -s "http://localhost:5087/api/statements?period=$LAST&repId=1" | grep -o '"id":[0-9]*' | head -1 | cut -d: -f2)
curl http://localhost:5087/api/statements/$STATEMENT

# A refund on a deal from the now locked month: clawed back this month
curl -X POST http://localhost:5087/api/deals/12/refunds -H "X-Actor: user1" -H "Content-Type: application/json" \
     -d "{\"amount\":6000,\"refundDate\":\"$(date +%F)\",\"reason\":\"Downgrade\"}"

# Book a deal split 60/40 and run the current month
curl -X POST http://localhost:5087/api/deals -H "X-Actor: user2" -H "Content-Type: application/json" \
     -d "{\"reference\":\"D-2001\",\"description\":\"Expansion, Customer S\",\"amount\":12000,\"closeDate\":\"$(date +%F)\",\"splits\":[{\"repId\":1,\"sharePercent\":60},{\"repId\":2,\"sharePercent\":40}]}"
curl -X POST http://localhost:5087/api/periods/$M/run -H "X-Actor: user1"

# What the senior plan pays on 45,000 of monthly sales
curl "http://localhost:5087/api/plans/2/calculate?sales=45000"

# Prepare next year's plan from the standard one, and promote R-001 to the senior plan from next month
curl -X POST http://localhost:5087/api/plans/1/copy -H "X-Actor: user1" -H "Content-Type: application/json" \
     -d '{"code":"STD-2027","name":"Standard plan 2027"}'
curl -X POST http://localhost:5087/api/reps/1/plan -H "X-Actor: user1" -H "Content-Type: application/json" \
     -d "{\"planId\":2,\"effectiveFrom\":\"$NEXT\"}"

# Clawbacks of the current month, and the history of last month's period
curl "http://localhost:5087/api/clawbacks?period=$M"
curl "http://localhost:5087/api/audit?entityType=CommissionPeriod&entityId=3"
```

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/plans` | List (`search`, `status`, `method`, paging) |
| GET | `/api/plans/{id}` | One plan with its tiers and the number of reps on it this month |
| POST | `/api/plans` | Create a draft (`code`, `name`, `method`, `tiers` of `from` and `ratePercent`) |
| PUT | `/api/plans/{id}` | Change a draft's name, method and tiers |
| POST | `/api/plans/{id}/activate` | Make the plan assignable |
| POST | `/api/plans/{id}/retire` | Stop the plan being assigned |
| POST | `/api/plans/{id}/copy` | New draft with the same method and tiers (`code`, optional `name`) |
| GET | `/api/plans/{id}/calculate` | Commission on an amount of monthly sales (`sales`) |
| GET | `/api/reps` | List (`search`, `isActive`, `planId` and `hasPlan` for the current month, paging) |
| GET | `/api/reps/{id}` | One rep with their current plan and plan history |
| POST | `/api/reps` | Create (`code`, `name`) |
| PUT | `/api/reps/{id}` | Rename |
| POST | `/api/reps/{id}/deactivate`, `/activate` | Change the active flag |
| POST | `/api/reps/{id}/plan` | Assign a plan from a month (`planId`, `effectiveFrom` as yyyy-MM) |
| GET | `/api/deals` | List (`search`, `repId`, `period`, `closedFrom`, `closedTo`, `status`, `hasRefunds`, paging) |
| GET | `/api/deals/{id}` | One deal with its split, credits and refunds |
| POST | `/api/deals` | Book a deal (`reference`, `description`, `amount`, `closeDate`, `splits` of `repId` and `sharePercent`) |
| PUT | `/api/deals/{id}` | Change a deal without refunds |
| POST | `/api/deals/{id}/void` | Void a deal (optional `reason`) |
| POST | `/api/deals/{id}/refunds` | Record a refund (`amount`, `refundDate`, optional `reason`) |
| GET | `/api/clawbacks` | List (`repId`, `dealId`, `period`, `originalPeriod`, paging) |
| GET | `/api/clawbacks/{id}` | One clawback |
| GET | `/api/periods` | List months with their status and totals (`status`, `year`, `needsRerun`, paging) |
| GET | `/api/periods/{yyyy-MM}` | One month, with its deals and clawbacks counted now |
| POST | `/api/periods/{yyyy-MM}/run` | Calculate the month and write its draft statements |
| POST | `/api/periods/{yyyy-MM}/lock` | Make the month and its statements final |
| GET | `/api/statements` | List (`period`, `repId`, `status`, `planId`, `hasClawbacks`, paging) |
| GET | `/api/statements/{id}` | One statement with its deal, tier and clawback lines and summary |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details:

- `400` for invalid input, with field errors, and for unreadable bodies, query values or months.
- `404` for unknown records.
- `409` for invalid status changes, with a `code`, and for duplicates and stale updates.
- `422` for broken business rules, with a `code` such as:
  - `period_locked`, `period_needs_rerun`, `period_not_ended`, `earlier_period_unlocked`;
  - `rep_without_plan`, `split_not_100`, `refund_exceeds_deal`;
  - `tier_rate_lower`, `assignment_in_locked_period`.

## Project layout

```
src/
  domain/          Plans and tiers, reps, deals and refunds, clawbacks, periods, statements, the calculators
  application/     Use cases, request validation, paging, DTOs, repository ports
  infrastructure/  Drizzle schema and repositories, change tracking with audit, events, seed data
  api/             Fastify routes, error mapping, settings, server start-up
drizzle/           Generated SQL migrations
test/
  unit/            Domain, calculation and validation rules, no database
  integration/     The HTTP API against an in-memory SQLite database, including concurrent requests
```

The calculations live in plain classes without database access:

- `TierCalculator` applies a plan's tiers;
- `DealSplits` divides a deal between reps;
- `CommissionCalculator` works out a month for every rep;
- `ClawbackCalculator` works out what each rep gives back for a refund;
- `CommissionPeriod` holds the run and lock rules.

Routes only read the request and call an application service. Times come from a `Clock`, so
tests use a manual clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).
