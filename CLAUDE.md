# CLAUDE.md - AI Assistant Guide for SGEEP.Web

## UI Design System

**Before writing or modifying ANY UI (Razor views, CSS, email HTML, error pages), read `DESIGN.md` at the repo root.** It defines the design system (Cal.com-inspired): white canvas, black primary CTAs (`#111111`), Inter body, Cal Sans display headlines with negative letter-spacing (-0.5 to -2px), 8px button/input radius, 12px card radius. Dark surface (`#101010`) is reserved for the footer and the featured pricing tier — nowhere else. Accent blue (`#3b82f6`) and badge pastels never appear on primary CTAs.

The tokens are implemented in `SGEEP.Web/wwwroot/css/sgeep-theme.css` as CSS variables (`--sg-primary`, `--sg-canvas`, `--sg-hairline`, etc.) plus Bootstrap overrides. Prefer those variables and existing Bootstrap classes (`btn-primary`, `card`, `badge`, `alert`) — they already render with the Cal palette. Do not reintroduce navy/blue gradients or hard-coded hex values that conflict.

Standalone pages (`Login.cshtml`, `Logout.cshtml`, `Error.cshtml`) bypass `_Layout.cshtml`; they still include `~/css/sgeep-theme.css` and use the same tokens, SRI hashes on CDN assets, and external `~/js/site.js` (never inline `<script>` or `onclick=` handlers, which are blocked by CSP).

## Project Overview

SGEEP (Sistema de Gestão de Estágios para Escolas Profissionais) is an internship and professional employability management system built as an ASP.NET Core 10 MVC application with a layered architecture. The UI and domain language is **Portuguese**.

## Architecture

```
SGEEP.Web/              # ASP.NET Core MVC - Controllers, Views, Services, Middleware, SGEEP.Web.sln
SGEEP.Core/             # Domain layer - Entities and Enums (no dependencies)
SGEEP.Infrastructure/   # Data layer - EF Core DbContext, Migrations (depends on Core)
SGEEP.Tests/            # Unit & controller tests - xUnit + Moq with InMemory DB
```

### Entity Relationships

```
Curso (1) ──── (N) Aluno
Curso (1) ──── (N) Professor
Aluno (1) ──── (N) Estagio
Professor (1) ── (N) Estagio
Empresa (1) ── (N) Estagio
Estagio (1) ── (N) RegistoHoras
Estagio (1) ── (N) Relatorio
Estagio (1) ── (1) Avaliacao
IdentityUser (1) ── (0..1) Aluno | Professor | Empresa
```

### Key Enums (`SGEEP.Core/Enums/Enums.cs`)

- **TipoUtilizador**: Administrador, Professor, Aluno, Empresa
- **EstadoEstagio**: Pendente, Ativo, Concluido, Cancelado
- **EstadoRelatorio**: Rascunho, Submetido, EmRevisao, Aprovado, Rejeitado
- **EstadoHoras**: Pendente, Validado, Rejeitado

## Tech Stack

- **.NET 10.0 (LTS)** with nullable reference types and implicit usings
- **PostgreSQL** via Npgsql.EntityFrameworkCore.PostgreSQL (EF Core 10)
- **ASP.NET Core Identity** for authentication/authorization (4 roles)
- **Supabase Storage** (`Supabase.Storage` v8 NuGet) for private report storage + short-lived signed download URLs
- **Bootstrap 5.3.3** + Bootstrap Icons 1.11.3 (CDN with SHA-384 SRI)
- **jQuery** with unobtrusive validation (`wwwroot/lib/`)
- **QuestPDF** for PDF generation, **ClosedXML** for Excel import/export
- **MailKit 5** for SMTP email delivery (explicit TLS/STARTTLS via `Email:UsarSsl`)

## Development Commands

> The solution file is located at `SGEEP.Web/SGEEP.Web.sln`.

```bash
# Restore and build
dotnet restore SGEEP.Web/SGEEP.Web.sln
dotnet build SGEEP.Web/SGEEP.Web.sln --no-restore

# Run the web application
dotnet run --project SGEEP.Web

# Run tests
dotnet test SGEEP.Web/SGEEP.Web.sln

# Audit transitive NuGet dependencies
dotnet list SGEEP.Web/SGEEP.Web.sln package --vulnerable --include-transitive

# Add a new EF Core migration
dotnet ef migrations add <MigrationName> --project SGEEP.Infrastructure --startup-project SGEEP.Web

# Apply migrations
dotnet ef database update --project SGEEP.Infrastructure --startup-project SGEEP.Web
```

### Local URLs

- HTTP: `http://localhost:5267`
- HTTPS: `https://localhost:7110`

## Code Conventions

### Language

- All UI text, variable names, entity names, and comments are in **Portuguese**. Follow this convention for new code.

### Naming

- **PascalCase** for classes, methods, properties, and public members
- **camelCase** for local variables and parameters
- Controller names use plural Portuguese nouns (e.g., `AlunosController`, `EmpresasController`)
- ViewModels are suffixed with `ViewModel` (e.g., `EstagioViewModel`)

### Patterns

- **Controllers**: Use `[Authorize]` attributes for access control; role checks via `[Authorize(Roles = "...")]`. Always resolve the authenticated entity by `ApplicationUserId` + `Ativo`/`Ativa` (fail-closed with `Forbid()`).
- **Anti-forgery**: All POST actions use `[ValidateAntiForgeryToken]`
- **Async**: All data-access methods are async (`async Task<IActionResult>`)
- **Eager loading**: Use `.Include()` (plus `.AsSplitQuery()` when loading multiple collections) and `.AsNoTracking()` on read-only queries
- **Case-insensitive search**: Use `PesquisaHelper.FiltrarContem(...)` (`EF.Functions.ILike` on PostgreSQL with wildcard escaping; InMemory-safe fallback in tests)
- **Pagination**: Use `PaginatedList<T>` helper for list views (auto-clamps `pageIndex` / `pageSize`)
- **Alerts**: `TempData["Sucesso"]` and `TempData["Erro"]` are rendered globally in `_Layout.cshtml` — do not duplicate alert banners inside individual views
- **Audit logging**: Use `AuditoriaService` to log significant mutations with user/IP tracking
- **Notifications**: Use `NotificacaoService` for user notification CRUD
- **Identity sync**: Use `ContaIdentityService` when updating emails, locking/unlocking accounts, or rolling back orphaned `IdentityUser` rows on create failure

### Validation

- Data annotations on ViewModels and entities (keep `[MaxLength]` aligned between both)
- Custom `NifValidationAttribute` (and static `NifValidationAttribute.EhValido`) for Portuguese NIF validation (module 11, valid prefixes `1,2,3,5,6,7,8,9` and `45`)
- Password: 8+ characters, requires digit and uppercase, no special character requirement

### Security

- Security headers assigned via indexer in `Program.cs` (`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`, `Content-Security-Policy` with `script-src 'self' https://cdn.jsdelivr.net`, `frame-ancestors 'none'`, `base-uri 'self'`, `form-action 'self'`). `X-XSS-Protection` is intentionally omitted per modern OWASP guidance.
- All UI JS lives in `SGEEP.Web/wwwroot/js/site.js` using `data-sg-*` attributes (no inline `<script>`, `onclick=`, or `javascript:` URLs).
- `UseForwardedHeaders()` enabled before HTTPS redirection and rate limiting.
- `UseRateLimiter()` runs **after** `UseRouting()` so endpoint `[EnableRateLimiting("login")]` (10 req/min) is enforced.
- Account lockout after 5 failed attempts (15-minute lockout); deactivated accounts use `LockoutEnd = DateTimeOffset.MaxValue` + `UpdateSecurityStampAsync` and cannot be unlocked by `ResetPassword`.
- `ForcePasswordChangeMiddleware` enforces password change via `"MustChangePassword"` claim.
- Default Identity UI `Register`, `Manage/Email`, and `Manage/DeletePersonalData` are overridden and disabled; `Manage/ChangePassword` redirects to `/Account/ChangePassword`.
- Email HTML interpolations pass user input through `EmailTemplates.Texto(...)`.

## Project Structure Details

### Controllers (`SGEEP.Web/Controllers/`)

| Controller | Purpose |
|---|---|
| `HomeController` | Role-based redirect hub and error page |
| `AccountController` | Password change, admin/DC password reset, user listing |
| `AlunosController` | Student CRUD (Admin / Course Director) |
| `AlunoController` | Student self-service portal (`MeuEstagio`) |
| `CursosController` | Course CRUD (Admin) |
| `EmpresasController` | Company CRUD (Admin creates/edits/deactivates; Professor reads) |
| `EmpresaPortalController` | Company tutor portal (internships & hour validation) |
| `ProfessoresController` | Teacher CRUD (Admin) |
| `EstagiosController` | Internship lifecycle (create, edit, activate, cancel, conclude + grade) |
| `RegistoHorasController` | Hour log submission (including resubmitting rejected days) & validation |
| `RelatoriosController` | Report upload (Supabase Storage), signed-URL download & evaluation |
| `ExportController` | Excel (ClosedXML) & PDF (QuestPDF) exports |
| `ImportController` | Bulk XLSX/CSV import for students and teachers (Admin) |
| `DashboardController` | Role-specific KPI dashboards |
| `NotificacoesController` | In-app notification inbox & read state |
| `AuditoriaController` | Audit log viewer (Admin) |

### Services (`SGEEP.Web/Services/`)

- **AuditoriaService** — Audit trail logging (action, entity, details, IP, user, timestamp)
- **NotificacaoService** — In-app notification CRUD operations
- **ContaIdentityService** — Keeps `IdentityUser` synchronized with domain entities (email/username, permanent lockout + security stamp invalidation, rollback on failure)
- **EmailService** / **IEmailService** — MailKit SMTP delivery respecting `UsarSsl` and safe address parsing
- **EmailTemplates** — HTML-escaped Cal-themed email fragments
- **SupabaseStorageService** / **IFicheiroStorageService** — Supabase Storage uploads, deletes, and short-lived signed download URLs with enforced timeout and cancellation

### Middleware (`SGEEP.Web/Middleware/`)

- **ForcePasswordChangeMiddleware** — Redirects users with `"MustChangePassword"` claim to `/Account/ChangePassword`

### Database Seeding (`SGEEP.Web/Data/SeedData.cs`)

Seeds 4 roles (`Administrador`, `Professor`, `Aluno`, `Empresa`) and an initial admin user on startup using `Seed:AdminEmail` / `Seed:AdminPassword` (or a random 16-char password via `PasswordGenerator` logged once on first boot). Eight courses are seeded via `ApplicationDbContext.OnModelCreating()`.

## Testing & CI

- **Framework**: xUnit + Moq with EF Core InMemory (`TestDbHelper.CreateContext()`)
- **Test files**: `SGEEP.Tests/UnitTests.cs` and `SGEEP.Tests/ControllerAndSecurityTests.cs`
- **CI**: `.github/workflows/ci.yml` runs restore, Release build, tests, and NuGet vulnerability audit on every push/PR to `master`.

## Configuration & Git Practices

- Connection strings and secrets are supplied via environment variables or .NET User Secrets (`aspnet-SGEEP.Web-b05d8485-2cbb-49e1-a3eb-240add3957c5`).
- See `SGEEP.Web/appsettings.json.example` for the full template.
- `appsettings.json` and `appsettings.*.json` are gitignored and untracked — never commit credentials or `Trust Server Certificate=true`.
- Every EF Core migration must include `[Migration]` and `[DbContext]` attributes (`.Designer.cs`), enforced by unit test.
