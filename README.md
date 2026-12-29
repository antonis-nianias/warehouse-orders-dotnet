# Warehouse & Orders Management System

A full-stack warehouse and order management application built as a **personal portfolio project (2026)** by **Antonios Nianias**, Software Engineer based in **Thessaloniki, Greece**.

It models the core of a small ERP/warehouse workflow: product catalogue, stock levels with a full movement ledger, low-stock alerts, customer orders with an enforced status workflow and audit history, and role-based access control.

## Tech stack

| Layer | Technology |
|---|---|
| Backend API | C# / ASP.NET Core Web API (.NET 8) |
| ORM / Database | Entity Framework Core + PostgreSQL (Npgsql) |
| Authentication | JWT bearer tokens, BCrypt password hashing, role policies |
| Validation | FluentValidation |
| API docs | Swagger / OpenAPI (Swashbuckle) |
| Frontend | React 18 + TypeScript + Vite |
| Tests | xUnit (unit tests + HTTP integration tests with WebApplicationFactory) |
| DevOps | Docker, Docker Compose, GitHub Actions CI |

## Features

- **Authentication & roles** — JWT login; four roles: `Admin`, `Manager`, `Operator`, `Viewer` (read-only). Only Admins can create accounts; only Admin/Manager can manage the product catalogue; Operator and above can create orders and move stock.
- **Products & inventory** — CRUD with unique SKUs, search, category filter, low-stock filter, pagination.
- **Stock movement ledger** — every stock change (inbound, outbound, adjustment) is recorded with signed quantity, resulting stock, reason and user. Stock can never go negative.
- **Low-stock alerts** — `GET /api/inventory/low-stock` lists active products at or below their reorder level.
- **Order workflow** — `Draft → Pending → Approved → Picking → Shipped → Delivered`, with `Cancelled` reachable from early states. Transitions are validated server-side against a single state machine.
  - Creating an order does **not** touch stock.
  - **Approving** deducts stock atomically (all lines validated first) and writes outbound movements.
  - **Cancelling** an approved/picking order returns stock with inbound movements.
  - Order lines keep a **price snapshot** from order creation time.
  - Every transition is stored in an **audit history** (from/to status, user, note, timestamp).
- **Dashboard stats** — product count, low-stock count, pending/in-progress orders, inventory value, open orders value.
- **React dashboard** — login page with demo accounts, stat cards, product table with filters and stock adjustment, order table with workflow action buttons, low-stock panel. Write actions are hidden for the Viewer role (and rejected by the API regardless).

## Architecture

```
frontend/ (React + TypeScript, Vite)
    │  HTTP/JSON, JWT in Authorization header
    ▼
backend/src/WarehouseOrders.Api/
    Controllers/   HTTP layer: routing, authorization policies, input validation
    Services/      Business rules: auth, products/stock, order workflow
    Domain/        Entities, enums, order workflow state machine
    Data/          EF Core DbContext, demo data seeder
    Dtos/          Request/response contracts + FluentValidation validators
    Auth/          JWT token creation, policy names
    Middleware/    Global exception handling → clean { "error": "..." } responses
    │
    ▼
PostgreSQL (Docker Compose) — or in-memory DB when no connection string is set (demo/test mode)
```

Design notes:

- Controllers stay thin; all business rules live in services, which are unit-tested directly against an EF Core in-memory database.
- DTOs are used everywhere — entities are never exposed over the API.
- Domain errors throw `DomainException` with an HTTP status code; one middleware turns them into consistent JSON errors.
- The order state machine (`OrderWorkflow`) is the single source of truth for allowed transitions; the API also returns `nextStatuses` so the UI renders exactly the legal actions.

## Run with Docker Compose (recommended)

Requirements: Docker with Compose.

```bash
docker compose up --build
```

- Frontend dashboard: http://localhost:3000
- API: http://localhost:8080
- Swagger UI: http://localhost:8080/swagger
- Health check: http://localhost:8080/health

PostgreSQL data persists in the `pgdata` volume. Copy `.env.example` to `.env` to change the database password and JWT signing key.

## Run locally without Docker

Backend (uses an in-memory database with seeded demo data when no connection string is configured):

```bash
cd backend
dotnet run --project src/WarehouseOrders.Api --urls http://localhost:8080
```

To use PostgreSQL instead, set the connection string:

```bash
ConnectionStrings__Default="Host=localhost;Port=5432;Database=warehouse_orders;Username=warehouse;Password=..." \
  dotnet run --project src/WarehouseOrders.Api --urls http://localhost:8080
```

Frontend (Vite dev server proxies `/api` to `http://localhost:8080`):

```bash
cd frontend
npm install
npm run dev        # http://localhost:5173
```

## Demo users

Seeded automatically on first run against an empty database. Password for all accounts: `Demo123!`

| Email | Role | Can do |
|---|---|---|
| `admin@warehouse.local` | Admin | Everything, including creating users |
| `manager@warehouse.local` | Manager | Products, stock, orders |
| `operator@warehouse.local` | Operator | Stock movements, orders |
| `viewer@warehouse.local` | Viewer | Read-only |

> These are demo credentials for local evaluation only. Change the JWT signing key and remove/rotate seeded accounts before any real deployment.

## API examples (curl)

Login and capture the token:

```bash
TOKEN=$(curl -s -X POST http://localhost:8080/api/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"operator@warehouse.local","password":"Demo123!"}' | jq -r .token)
```

List products (search + pagination):

```bash
curl -s "http://localhost:8080/api/products?search=door&page=1&pageSize=10" \
  -H "Authorization: Bearer $TOKEN"
```

Low-stock alerts:

```bash
curl -s http://localhost:8080/api/inventory/low-stock -H "Authorization: Bearer $TOKEN"
```

Create an order, then approve it (approval deducts stock):

```bash
curl -s -X POST http://localhost:8080/api/orders \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"customerName":"Demo Customer IKE","items":[{"productId":1,"quantity":5}]}'

curl -s -X PATCH http://localhost:8080/api/orders/2/status \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"toStatus":"Approved","note":"Stock checked"}'
```

Adjust stock manually:

```bash
curl -s -X POST http://localhost:8080/api/products/1/stock-movements \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"type":"Inbound","quantityDelta":50,"reason":"Supplier delivery"}'
```

### Main endpoints

| Method | Endpoint | Role | Description |
|---|---|---|---|
| POST | `/api/auth/login` | public | Login, returns JWT |
| GET | `/api/auth/me` | any | Current user |
| POST | `/api/auth/register` | Admin | Create user |
| GET | `/api/products` | any | List/search/filter/paginate products |
| POST | `/api/products` | Admin, Manager | Create product |
| PUT | `/api/products/{id}` | Admin, Manager | Update product |
| POST | `/api/products/{id}/stock-movements` | Operator+ | Adjust stock (ledger entry) |
| GET | `/api/inventory/low-stock` | any | Low-stock alerts |
| GET | `/api/inventory/movements` | any | Stock movement ledger |
| GET | `/api/orders` | any | List/filter orders |
| POST | `/api/orders` | Operator+ | Create order (Pending) |
| PATCH | `/api/orders/{id}/status` | Operator+ | Workflow transition |
| GET | `/api/dashboard/stats` | any | Dashboard statistics |
| GET | `/health` | public | Health check |

## Tests

```bash
cd backend
dotnet test WarehouseOrders.sln
```

Unit tests cover the workflow state machine, stock deduction/restock on approve/cancel, insufficient-stock rejection, low-stock and pagination logic, duplicate SKU rejection, login/JWT and validators. Integration tests run the real HTTP pipeline (`WebApplicationFactory`) and verify authentication, role enforcement (Viewer gets 403 on writes) and seeded data.

## Project structure

```
warehouse-orders-dotnet/
├── backend/
│   ├── WarehouseOrders.sln
│   ├── Dockerfile
│   ├── src/WarehouseOrders.Api/     # ASP.NET Core Web API
│   └── tests/WarehouseOrders.Tests/ # xUnit tests
├── frontend/                        # React + TypeScript (Vite)
│   ├── Dockerfile
│   └── src/
│       ├── api/client.ts            # Typed API client with JWT handling
│       └── App.tsx                  # Login + dashboard UI
├── docker-compose.yml               # PostgreSQL + API + frontend
└── .github/workflows/ci.yml         # Backend tests + frontend build on push/PR
```

## Author

**Antonios Nianias** — Software Engineer, Thessaloniki, Greece.
Personal portfolio project, 2026. Built to demonstrate C#/.NET, EF Core, PostgreSQL, JWT security, React/TypeScript, Docker and CI in one coherent business application.
