# PriceRule

A pricing and promotions engine. Products have a base price. Customers can belong to a customer
group, and they can have prices agreed with them alone. Price lists apply for a period, either to
every customer or to one group, and can lower the price for larger quantities. Promotions take a
percentage or a fixed amount off for a date range, and are either combinable or exclusive. A quote
endpoint prices a basket for a customer and explains, line by line, which rules applied and why
the others did not.

Backend only: a TypeScript HTTP API on Node.js with Fastify, Drizzle ORM and SQLite
(better-sqlite3), split into domain, application, infrastructure and api layers, with Vitest
unit and integration tests.

## How a price is worked out

Each line of a basket is priced in three steps, always in this order.

1. **The starting price**, by precedence. The first of these that has a price for the product on
   the quote date wins:
   1. the **customer price** agreed with the customer;
   2. the **group price list**, the active list of the customer's group;
   3. the **general price list**, the active list for every customer;
   4. the product's **base price**.

   A customer price is **net**: when it applies, the line ends there, with no volume break or
   promotion.
2. **The volume break** of the price list that gave the starting price. A break gives a lower unit
   price from a quantity on the line, for example 20.00 from 10 units and 18.50 from 50. The break
   with the highest quantity reached applies.
3. **Promotions**, on the price after the volume break. A promotion is eligible when:
   - it runs on the quote date;
   - it targets the product, through all products, the product's category or a list of products;
   - it is open to the customer's group;
   - the line has its minimum quantity.

   Eligible promotions are then applied as follows:
   - **Combinable promotions stack.** Percentages come first, largest first, each on the price left
     by the one before. Fixed amounts follow.
   - **An exclusive promotion applies on its own.** It is used only when it takes off more than the
     combinable promotions together; on a tie, the combinable ones are kept.
   - **Of several exclusive promotions, the largest discount wins.** On a tie, the one set up first
     wins.
   - A discount never takes a price below zero.

Every rule the quote looked at is listed on the line with `applied` and a `reason`, for example:

```
TRADE-2026 20.00, then SPRING-TOOLS 18.00

applied  GroupPriceList  TRADE-2026    Price from price list TRADE-2026, the price list of customer group TRADE, which applies from ... with no end date.
skipped  GeneralPriceList GEN-CURRENT  Price list GEN-CURRENT has 22.00, but the customer group's price list takes precedence over the general price list.
skipped  BasePrice       TL-HAMMER     The base price of 24.00 is only used when nothing else has a price; the customer group's price list takes precedence.
applied  Promotion       SPRING-TOOLS  Promotion SPRING-TOOLS: 10% off, category TOOLS, ... Combinable with other promotions: 2.00 off 20.00.
```

Other reasons tell you, for example:

- that the next volume break starts at 50 units;
- that an exclusive promotion gave more than the combinable ones together;
- that a promotion is only for another customer group, or needs more units on the line.

Amounts are in one currency and kept to cents. Percentage discounts are rounded to the cent on each
unit, with halves rounded away from zero.

## What is built

- **Catalogue**:
  - categories;
  - products with a unique SKU, a category and a base price, which can be deactivated. An inactive
    product cannot be quoted.
- **Customers**:
  - customer groups;
  - customers with a unique number and an optional group, which can be deactivated. An inactive
    customer cannot be quoted.
- **Customer prices**: a unit price for one customer and one product, valid from a date and
  optionally until a date.
  - Two prices for the same customer and product cannot overlap.
  - A price can be changed or withdrawn.
- **Price lists with validity dates**: a list is either general or for one customer group. It
  holds a unit price per product, with up to ten volume breaks, each cheaper than the price for
  fewer units.
  - Statuses: `Draft → Active → Archived`, and `Draft → Archived`. Any other status change is
    rejected with `409 Conflict`.
  - Prices are set while the list is a draft.
  - Activation needs at least one price and a period that has not ended.
  - Two active lists for the same customers (the general list, or one group's) cannot overlap.
    The check holds the database write lock, so two overlapping lists activated at the same moment
    cannot both succeed.
  - An active list can have its end date brought forward, to make room for the next one.
  - A list can be copied into a new draft with the same prices, to prepare the next price change.
- **Promotions**: a percentage (up to 100%) or a fixed amount off each unit.
  - Each runs for a date range of at most 366 days.
  - It targets all products, one category or chosen products. It can be limited to a customer
    group and to lines with a minimum quantity.
  - It is combinable or exclusive, as described above.
  - Statuses: `Draft → Scheduled → Running → Ended`, plus `Cancelled` from any of the first three.
    - Publishing a draft starts it at once if its first day has come; otherwise it is scheduled.
    - Only a draft can be changed.
  - A background job runs every hour (on start-up too) and brings the statuses in line with the
    calendar. It starts scheduled promotions on their first day and ends running ones after their
    last. `POST /api/promotions/run-schedule` runs it on demand.
  - Quotes go by the dates, so a quote for a future date includes the promotions scheduled for it.
- **Quotes**: `POST /api/quotes` prices a basket of up to 100 lines for a customer (or for no
  customer, at general prices) on a date (today by default).
  - Lines name products by id or SKU.
  - Each line returns the list price, the price after any volume break, the net unit price, the
    gross, discount and net amounts, a one-line summary and every rule considered, with the reason.
  - The basket returns its totals and the rules applied.
  - `GET /api/products/{id}/price` prices a single product for a customer and quantity in the same
    way.
  - A quote is a calculation only; it changes nothing.
- **Audit trail**: every insert, update and delete is written to an audit table in the same
  transaction. Each entry records:
  - the changed values, including the entries of price lists;
  - the actor, from the `X-Actor` header;
  - the time.

  Status changes are summarised as "Status changed from X to Y". Entity types are the class names,
  such as `PriceList`, `PriceListEntry`, `Promotion` and `CustomerPrice`.
- **Domain events**, published after the transaction commits to any handler registered on the
  event dispatcher:
  - `PriceListActivated`;
  - `PromotionStarted`;
  - `PromotionEnded`, which says whether the promotion was cancelled.

  No handlers are registered yet; they are the hook for the features below.
- **Concurrency**: every write runs in one SQLite transaction that takes the write lock before it
  reads, so a rule check and the change it allows cannot be split by another request. Every
  record also has a version number, and saving a stale copy returns `409 Conflict`.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100). Each
  returns `items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and
  `hasNextPage`.
- **Seed data**, dated relative to today, covering each case above:
  - **Price lists**: an archived general list, the current one ending in 29 days, and the next one
    from day 30; group lists for trade and wholesale customers, a draft group list, and a group
    with no list.
  - **Products**: products with volume breaks, a product on no list (priced at its base price),
    and an inactive product.
  - **Customer prices**: current, expired and future ones.
  - **Promotions**: combinable and exclusive ones that each win somewhere; promotions limited to a
    group or a minimum quantity; and promotions that are scheduled, ended, cancelled or still a
    draft.
  - **Customers**: an inactive customer.

## Not built yet

These are deliberately left for later. The domain events above leave room for them, and so does
the design. For example:

- every price comes with a list of the rules behind it;
- promotions already distinguish combinable from exclusive.

The features are:

- Bundles and buy-one-get-one
- Coupons
- Multi-currency: all amounts are in one currency
- Tax: prices and totals are without tax
- Approval for manual price overrides: a quote cannot override a price yet
- Scheduled price changes: a product's base price changes as soon as it is edited (price lists
  with a future start date already let a whole list take over on a date)

Authentication is also outside the current scope: the `X-Actor` header only labels audit entries
and the people who activate or cancel price lists and promotions.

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

The API listens on `http://localhost:5086`. On start-up it applies the migrations in `drizzle/`
to a SQLite file named `pricerule.db` in the current folder, then loads the seed data if the
database is empty, with dates relative to today. Delete the file to start over.

Settings are read from environment variables:

| Variable | Default | Meaning |
| --- | --- | --- |
| `PORT` | `5086` | Port to listen on |
| `HOST` | `127.0.0.1` | Address to listen on |
| `DATABASE_PATH` | `pricerule.db` | SQLite database file |
| `SEED_SAMPLE_DATA` | `true` | Load sample data into an empty database |
| `PROMOTION_JOB_ENABLED` | `true` | Run the promotion schedule job |
| `PROMOTION_JOB_INTERVAL_MINUTES` | `60` | How often the job runs, from 1 to 1440 minutes |
| `LOG_LEVEL` | `info` | Log level (`fatal`, `error`, `warn`, `info`, `debug`) |

To add a migration after changing `src/infrastructure/persistence/schema.ts`:

```bash
npm run db:generate
```

## Example requests

The ids refer to the seed data in a new database:

| Kind | Seed ids |
| --- | --- |
| Customers | 1 to 5 are `C-001` to `C-005`: trade, wholesale, no group, trade with agreed prices, and a group without a list |
| Products | 1 `TL-HAMMER`, 2 `TL-DRILL`, 3 `TL-SAW`, 8 `SF-GLOVES`, 10 `PT-WHITE-5L` |
| Price lists | 2 `GEN-CURRENT`, 4 `TRADE-2026` |

```bash
# A trade customer: group prices, a volume break, and promotions for trade customers and bulk orders
curl -X POST http://localhost:5086/api/quotes -H "Content-Type: application/json" \
     -d '{"customerId":1,"lines":[{"sku":"TL-HAMMER","quantity":1},{"sku":"PT-WHITE-5L","quantity":2},{"sku":"FS-SCREW-100","quantity":300}]}'

# No group: an exclusive promotion wins on gloves and the saw, the combinable one on the drill
curl -X POST http://localhost:5086/api/quotes -H "Content-Type: application/json" \
     -d '{"customerId":3,"lines":[{"sku":"SF-GLOVES","quantity":1},{"sku":"TL-SAW","quantity":1},{"sku":"TL-DRILL","quantity":1}]}'

# An agreed customer price is net: no promotion applies to it
curl -X POST http://localhost:5086/api/quotes -H "Content-Type: application/json" \
     -d '{"customerId":4,"lines":[{"productId":2,"quantity":6}]}'

# The same basket in five weeks: the next general list and the scheduled paint sale apply
curl -X POST http://localhost:5086/api/quotes -H "Content-Type: application/json" \
     -d "{\"customerId\":3,\"date\":\"$(date -d '+35 days' +%F)\",\"lines\":[{\"sku\":\"PT-WHITE-5L\",\"quantity\":4}]}"

# The price of one product for a customer and quantity
curl "http://localhost:5086/api/products/1/price?customerId=1&quantity=12"

# Prepare next quarter's trade prices: copy the list, change a price, end the current list, activate
NEXT=$(date -d '+90 days' +%F)
curl -X POST http://localhost:5086/api/price-lists/4/copy -H "X-Actor: user1" -H "Content-Type: application/json" \
     -d "{\"code\":\"TRADE-NEXT\",\"name\":\"Trade prices, next quarter\",\"validFrom\":\"$NEXT\"}"
curl -X PUT http://localhost:5086/api/price-lists/7/entries/1 -H "X-Actor: user1" -H "Content-Type: application/json" \
     -d '{"unitPrice":21.00,"breaks":[{"minQuantity":10,"unitPrice":19.50}]}'
curl -X POST http://localhost:5086/api/price-lists/4/end -H "X-Actor: user1" -H "Content-Type: application/json" \
     -d "{\"validTo\":\"$(date -d '+89 days' +%F)\"}"
curl -X POST http://localhost:5086/api/price-lists/7/activate -H "X-Actor: user1"

# A combinable 5% off fasteners for wholesale customers, published at once
curl -X POST http://localhost:5086/api/promotions -H "X-Actor: user2" -H "Content-Type: application/json" \
     -d "{\"code\":\"FAST-5\",\"name\":\"Fasteners week\",\"discountType\":\"Percentage\",\"value\":5,\"startsOn\":\"$(date +%F)\",\"endsOn\":\"$(date -d '+7 days' +%F)\",\"target\":\"Category\",\"categoryId\":2,\"customerGroupId\":2}"
curl -X POST http://localhost:5086/api/promotions/11/activate -H "X-Actor: user2"

# Bring promotion statuses up to date now, then read the history of the new price list
curl -X POST http://localhost:5086/api/promotions/run-schedule
curl "http://localhost:5086/api/audit?entityType=PriceList&entityId=7"
```

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/categories` | List (`search`, paging) |
| GET | `/api/categories/{id}` | One category with its number of products |
| POST | `/api/categories` | Create (`code`, `name`) |
| PUT | `/api/categories/{id}` | Rename |
| GET | `/api/products` | List (`search`, `categoryId`, `isActive`, paging) |
| GET | `/api/products/{id}` | One product |
| POST | `/api/products` | Create (`sku`, `name`, `categoryId`, `basePrice`) |
| PUT | `/api/products/{id}` | Change name, category and base price |
| POST | `/api/products/{id}/deactivate`, `/activate` | Change the active flag |
| GET | `/api/products/{id}/price` | Price one product (`customerId`, `quantity`, `date`, all optional) |
| GET | `/api/customer-groups` | List (`search`, paging) |
| GET | `/api/customer-groups/{id}` | One group with its number of customers |
| POST | `/api/customer-groups` | Create (`code`, `name`) |
| PUT | `/api/customer-groups/{id}` | Rename |
| GET | `/api/customers` | List (`search`, `customerGroupId`, `hasGroup`, `isActive`, paging) |
| GET | `/api/customers/{id}` | One customer |
| POST | `/api/customers` | Create (`number`, `name`, optional `customerGroupId`) |
| PUT | `/api/customers/{id}` | Change name and group |
| POST | `/api/customers/{id}/deactivate`, `/activate` | Change the active flag |
| GET | `/api/customer-prices` | List (`customerId`, `productId`, `validOn`, paging) |
| GET | `/api/customer-prices/{id}` | One customer price |
| POST | `/api/customer-prices` | Agree a price (`customerId`, `productId`, `unitPrice`, `validFrom`, optional `validTo`) |
| PUT | `/api/customer-prices/{id}` | Change the price or its period |
| DELETE | `/api/customer-prices/{id}` | Withdraw the price |
| GET | `/api/price-lists` | List (`search`, `customerGroupId`, `isGeneral`, `status`, `inForceOn`, `productId`, paging) |
| GET | `/api/price-lists/{id}` | One list with its prices and volume breaks |
| POST | `/api/price-lists` | Create a draft (`code`, `name`, optional `customerGroupId`, `validFrom`, optional `validTo`) |
| PUT | `/api/price-lists/{id}` | Change a draft's name, group and period |
| PUT | `/api/price-lists/{id}/entries/{productId}` | Set a product's price and volume breaks (`unitPrice`, `breaks` of `minQuantity`, `unitPrice`) |
| DELETE | `/api/price-lists/{id}/entries/{productId}` | Take a product off a draft |
| POST | `/api/price-lists/{id}/activate` | Put the list in force for its period |
| POST | `/api/price-lists/{id}/end` | Bring an active list's end forward (`validTo`) |
| POST | `/api/price-lists/{id}/archive` | Retire the list |
| POST | `/api/price-lists/{id}/copy` | New draft with the same prices (`code`, `name`, `validFrom`, optional `validTo`) |
| GET | `/api/promotions` | List (`search`, `status`, `discountType`, `target`, `isExclusive`, `customerGroupId`, `categoryId`, `runsOn`, paging) |
| GET | `/api/promotions/{id}` | One promotion |
| POST | `/api/promotions` | Create a draft (`code`, `name`, `discountType`, `value`, `startsOn`, `endsOn`, `target`, optional `isExclusive`, `categoryId`, `productIds`, `customerGroupId`, `minQuantity`) |
| PUT | `/api/promotions/{id}` | Change a draft |
| POST | `/api/promotions/{id}/activate` | Publish: running from its first day, scheduled until then |
| POST | `/api/promotions/{id}/cancel` | Cancel (optional `reason`) |
| POST | `/api/promotions/run-schedule` | Start and end promotions due today |
| POST | `/api/quotes` | Price a basket (`customerId`, `date`, `lines` of `productId` or `sku` and `quantity`) |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details:

- `400` for invalid input, with field errors, and for unreadable bodies or query values. Products
  in a quote that do not exist are reported per line, such as `lines[0].sku`.
- `404` for unknown records.
- `409` for invalid status changes, with a `code`, and for duplicates and stale updates.
- `422` for broken business rules, with a `code` such as `price_list_overlap`,
  `customer_price_overlap`, `break_price_not_lower`, `duplicate_product` or `customer_inactive`.

## Project layout

```
src/
  domain/          Catalogue, customers, price lists, promotions, the pricing engine
  application/     Use cases, request validation, paging, DTOs, repository ports
  infrastructure/  Drizzle schema and repositories, change tracking with audit, events, promotion job, seed data
  api/             Fastify routes, error mapping, settings, server start-up
drizzle/           Generated SQL migrations
test/
  unit/            Domain, pricing and validation rules, no database
  integration/     The HTTP API against an in-memory SQLite database, including concurrent requests
```

The pricing engine lives in plain classes without database access:

- `ListPriceResolver` applies the precedence;
- `VolumeBreaks` chooses the break;
- `PromotionSelector` combines the promotions;
- `QuoteCalculator` prices a basket;
- `PromotionScheduler` moves promotions through their statuses.

Routes only read the request and call an application service. Times come from a `Clock`, so
tests use a manual clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).
