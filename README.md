<div align="center">

# SGEEP

**Sistema de Gestão de Estágios para Escolas Profissionais**

Plataforma web full-stack em **ASP.NET Core 10 MVC** para gerir todo o ciclo de vida da Formação em Contexto de Trabalho (FCT) — da atribuição de estágios à validação de horas, submissão de relatórios, avaliação final e auditoria.

<br />

[![CI](https://github.com/MacieiraPT/SGEEP.Web/actions/workflows/ci.yml/badge.svg)](https://github.com/MacieiraPT/SGEEP.Web/actions/workflows/ci.yml)
![.NET 10 LTS](https://img.shields.io/badge/.NET-10.0%20LTS-111111?style=flat&logo=dotnet&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-111111?style=flat&logo=postgresql&logoColor=white)
![Supabase Storage](https://img.shields.io/badge/Supabase-Storage-111111?style=flat&logo=supabase&logoColor=white)
![Bootstrap](https://img.shields.io/badge/Bootstrap-5.3.3-111111?style=flat&logo=bootstrap&logoColor=white)
![xUnit](https://img.shields.io/badge/Tests-xUnit%20%2B%20Moq-111111?style=flat)

<br />

[Funcionalidades](#-funcionalidades) · [Perfis](#-perfis-e-permissões) · [Arquitetura](#-arquitetura) · [Arranque Rápido](#-arranque-rápido) · [Configuração](#-variáveis-de-ambiente) · [Segurança](#-segurança) · [Testes](#-testes-e-ci)

</div>

---

## ✨ Funcionalidades

| Módulo | Descrição |
| :--- | :--- |
| **Gestão de Estágios** | Criação por Diretores de Curso, edição com proteção de datas face a horas registadas, ativação, cancelamento e conclusão com validação automática de pré-requisitos (data de fim, horas mínimas validadas e relatório aprovado). |
| **Registo de Horas** | Submissão diária com cálculo automático de horas líquidas (entrada, saída e pausa), limite de 16 h/dia, validação ou rejeição por professores e tutores de empresa, e **ressubmissão de dias rejeitados**. |
| **Relatórios & Storage** | Upload de ficheiros **PDF, DOCX e DOC** (até 10 MB) com verificação de *magic bytes*, armazenamento privado no **Supabase Storage** e descargas via **URLs assinados de curta duração**. |
| **Avaliação Final** | Registo estruturado de assiduidade, desempenho, relatório e nota final (escala 0–20) com comentários e notificação automática ao aluno. |
| **Importação em Massa** | Carregamento de alunos e professores via **XLSX ou CSV** (com parser RFC-4180, validação de NIF/email/tamanhos e templates prontos a descarregar). |
| **Exportação** | Relatórios estilizados em **Excel** (ClosedXML) e **PDF** (QuestPDF), filtrados automaticamente pelo âmbito do utilizador autenticado. |
| **Notificações & Email** | Alertas internos em tempo real com badge de não lidas e emails HTML responsivos (MailKit + TLS explícito). |
| **Dashboards & Auditoria** | Painéis de indicadores dedicados por perfil e trilha de auditoria pesquisável com utilizador, ação, entidade, timestamp e endereço IP. |

---

## 👥 Perfis e Permissões

| Perfil | Âmbito e Capacidades |
| :--- | :--- |
| **Administrador** | Gestão global de cursos, professores, alunos, empresas, utilizadores, importação em massa, reposição de passwords, exportação completa e consulta de auditoria. |
| **Diretor de Curso** *(Professor)* | Gestão de alunos do seu curso, criação/ativação/edição/cancelamento/conclusão de estágios do curso, reposição de password dos seus alunos, validação de horas e avaliação de relatórios. |
| **Professor Orientador** | Consulta dos alunos do seu curso e dos estágios atribuídos, validação de horas, avaliação de relatórios e exportação filtrada. |
| **Aluno** | Portal *O Meu Estágio*, registo e ressubmissão de horas, submissão/download de relatórios e consulta do progresso e notificações. |
| **Empresa** *(Tutor)* | Portal dedicado para acompanhar estagiários atribuídos e validar ou rejeitar registos de horas. |

> As contas são criadas exclusivamente por administradores ou diretores de curso (o registo público está desativado). No primeiro acesso, a alteração de password é obrigatória.

---

## 🏗 Arquitetura

O projeto segue uma arquitetura em camadas com separação explícita entre domínio, persistência e camada web:

```mermaid
flowchart LR
    Web["SGEEP.Web<br/>(MVC, Razor Views, Services, Middleware)"]
    Infra["SGEEP.Infrastructure<br/>(EF Core 10, Npgsql, Migrations)"]
    Core["SGEEP.Core<br/>(Entidades e Enums)"]
    Tests["SGEEP.Tests<br/>(xUnit, Moq, InMemory DB)"]

    PG[("PostgreSQL")]
    SB[("Supabase Storage<br/>(Bucket Privado)")]
    SMTP["Servidor SMTP<br/>(MailKit)"]

    Web --> Core
    Web --> Infra
    Infra --> Core
    Tests --> Web
    Tests --> Infra
    Tests --> Core

    Infra --> PG
    Web --> SB
    Web --> SMTP
```

### Modelo de Dados

```mermaid
erDiagram
    Curso ||--o{ Aluno : "tem"
    Curso ||--o{ Professor : "enquadra"
    Aluno ||--o{ Estagio : "realiza"
    Professor ||--o{ Estagio : "orienta"
    Empresa ||--o{ Estagio : "acolhe"
    Estagio ||--o{ RegistoHoras : "regista"
    Estagio ||--o{ Relatorio : "inclui"
    Estagio ||--o| Avaliacao : "termina com"
```

### Estrutura do Repositório

```text
SGEEP.Web/
├── .github/workflows/ci.yml   # Pipeline CI (build, testes, auditoria NuGet)
├── DESIGN.md                  # Sistema de design (paleta monocromática Cal-inspired)
├── SGEEP.Core/                # Camada de domínio (sem dependências externas)
│   ├── Entities/              # Aluno, Professor, Empresa, Curso, Estagio, etc.
│   └── Enums/                 # TipoUtilizador, EstadoEstagio, EstadoRelatorio, EstadoHoras
├── SGEEP.Infrastructure/      # Camada de dados
│   ├── Data/                  # ApplicationDbContext (Identity + 8 cursos base)
│   └── Migrations/            # Migrações EF Core para PostgreSQL
├── SGEEP.Web/                 # Aplicação ASP.NET Core 10 MVC
│   ├── SGEEP.Web.sln          # Ficheiro de solução
│   ├── Areas/Identity/        # Login, Logout e overrides de segurança do Identity
│   ├── Controllers/           # 16 controllers MVC
│   ├── Data/                  # SeedData (4 papéis + administrador inicial)
│   ├── Helpers/               # PasswordGenerator, ValidadorFicheiro, PesquisaHelper
│   ├── Middleware/            # ForcePasswordChangeMiddleware
│   ├── Models/                # Settings, PaginatedList e ViewModels
│   ├── Services/              # Auditoria, Notificacoes, ContaIdentity, Email, SupabaseStorage
│   ├── Validation/            # NifValidationAttribute (NIF português módulo 11)
│   ├── Views/                 # Views Razor e _Layout partilhado
│   └── wwwroot/               # Tema CSS (sgeep-theme.css), JS CSP-safe (site.js) e jQuery
└── SGEEP.Tests/               # Testes unitários, de controllers e de segurança
```

---

## 🛠 Stack Tecnológica

- **Backend**: .NET 10.0 (LTS) · ASP.NET Core MVC & Razor Pages · Entity Framework Core 10 · ASP.NET Core Identity
- **Base de Dados**: PostgreSQL via `Npgsql.EntityFrameworkCore.PostgreSQL`
- **Armazenamento**: Supabase Storage (`Supabase.Storage` v8)
- **Documentos**: QuestPDF (PDF) · ClosedXML (Excel XLSX)
- **Email**: MailKit 5 / MimeKit.Core
- **Frontend**: Bootstrap 5.3.3 · Bootstrap Icons 1.11.3 (CDN com SRI SHA-384) · jQuery Validation · Tema monocromático em [DESIGN.md](DESIGN.md) (`Inter` + `Cal Sans`)

---

## 🚀 Arranque Rápido

### Pré-requisitos

- [.NET 10 SDK (LTS)](https://dotnet.microsoft.com/download/dotnet/10.0)
- [PostgreSQL 14+](https://www.postgresql.org/) (local ou gerido, p. ex. Supabase)
- Bucket privado no [Supabase Storage](https://supabase.com/docs/guides/storage) *(necessário para upload/download de relatórios)*

### 1. Clonar o repositório

```bash
git clone https://github.com/MacieiraPT/SGEEP.Web.git
cd SGEEP.Web
```

### 2. Configurar variáveis de ambiente ou User Secrets

```bash
export ConnectionStrings__DefaultConnection="Host=<host>;Port=5432;Database=sgeep;Username=<user>;Password=<password>;SSL Mode=Require"
export Supabase__Url="https://<project-ref>.supabase.co"
export Supabase__ServiceKey="<service-role-key>"
export Supabase__NomeBucket="relatorios"
```

> Em alternativa, copie `SGEEP.Web/appsettings.json.example` para `SGEEP.Web/appsettings.json` *(ficheiro ignorado pelo Git — nunca faça commit de credenciais)* ou utilize `dotnet user-secrets --project SGEEP.Web`.

### 3. Compilar e executar

As migrações EF Core e o seeding inicial (4 papéis, 8 cursos e conta `Administrador`) são aplicados automaticamente no arranque:

```bash
dotnet restore SGEEP.Web/SGEEP.Web.sln
dotnet run --project SGEEP.Web
```

A aplicação fica disponível em:
- **HTTPS**: `https://localhost:7110`
- **HTTP**: `http://localhost:5267`

> Se `Seed__AdminPassword` não for definida, o sistema gera uma password aleatória de 16 caracteres e regista-a **uma única vez** nos logs do primeiro arranque. A alteração é exigida no primeiro login.

---

## ⚙ Variáveis de Ambiente

| Variável | Obrigatória | Predefinição | Descrição |
| :--- | :---: | :--- | :--- |
| `ConnectionStrings__DefaultConnection` | Sim | — | String de ligação PostgreSQL *(use `SSL Mode=Require` sem `Trust Server Certificate=true` em produção)*. |
| `Supabase__Url` | Para relatórios | — | URL do projeto Supabase (`https://<ref>.supabase.co`). |
| `Supabase__ServiceKey` | Para relatórios | — | Chave `service_role` / secret (apenas servidor — nunca expor ao cliente). |
| `Supabase__NomeBucket` | Não | `relatorios` | Nome do bucket privado no Supabase Storage. |
| `Supabase__SignedUrlSegundos` | Não | `60` | Validade (em segundos) dos URLs assinados de download. |
| `Supabase__TimeoutSegundos` | Não | `60` | Timeout (em segundos) para operações de storage. |
| `Email__ServidorSmtp` | Não | `""` | Servidor SMTP. Se vazio, o envio de email é ignorado *(e a importação mostra as passwords temporárias uma única vez no ecrã)*. |
| `Email__Porta` | Não | `587` | Porta SMTP (`465` usa SSL direto; restantes usam `STARTTLS` quando `UsarSsl=true`). |
| `Email__UsarSsl` | Não | `true` | Ativa TLS/STARTTLS explícito sem downgrade para texto limpo. |
| `Email__Utilizador` / `Email__Palavra` | Não | `""` | Credenciais de autenticação SMTP. |
| `Email__EmailRemetente` | Se SMTP ativo | `""` | Endereço de email remetente. |
| `Email__NomeRemetente` | Não | `SGEEP` | Nome apresentado no remetente. |
| `Seed__AdminEmail` | Não | `admin@sgeep.pt` | Email da conta administradora inicial. |
| `Seed__AdminPassword` | Não | *(aleatória)* | Password inicial do administrador (obrigatório alterar no 1.º login). |
| `ForwardedHeaders__KnownProxies__0` | Não | loopback | IP(s) explícito(s) de reverse proxies confiáveis (ou `KnownNetworks__0` em formato CIDR). |
| `ForwardedHeaders__TrustAllProxies` | Não | `false` | Apenas para plataformas PaaS geridas atrás de ingress controlado com IPs efémeros. |

---

## 🔒 Segurança

- **Content Security Policy estrita**: `script-src 'self' https://cdn.jsdelivr.net`, `frame-ancestors 'none'`, `base-uri 'self'`, `form-action 'self'` — zero scripts inline ou handlers `onclick`, com SRI (SHA-384) nos recursos de CDN.
- **Cabeçalhos HTTP**: `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy` restritiva e HSTS em produção.
- **Proteção contra força bruta**: Rate limiting por IP no login (**10 pedidos/min**, com suporte a `X-Forwarded-For`) e bloqueio automático após **5 tentativas falhadas** (15 minutos).
- **Controlo de acesso *fail-closed***: Autorização por papel e propriedade via `ApplicationUserId` + estado `Ativo`, sem auto-registo público, sem auto-eliminação de conta e sem desbloqueio acidental de contas desativadas via *reset* de password.
- **Sincronização Identity ↔ Domínio**: Alterações de email e desativações atualizam `IdentityUser` e invalidam o *security stamp* (revalidação a cada 5 min).
- **Anti-CSRF & XSS**: Tokens anti-forgery em todas as ações `POST`, escape automático Razor e `EmailTemplates.Texto(...)` em todos os emails HTML.
- **Uploads validados**: Verificação de extensão, tamanho (máx. 10 MB), leitura completa de *magic bytes* e armazenamento em bucket privado servido por URLs assinados.
- **Passwords criptográficas**: Geradas com `RandomNumberGenerator.GetInt32` (sem viés de módulo) e baralhamento Fisher–Yates.

---

## 🧪 Testes e CI

```bash
# Compilar a solução
dotnet build SGEEP.Web/SGEEP.Web.sln

# Executar todos os testes unitários e de segurança
dotnet test SGEEP.Web/SGEEP.Web.sln

# Verificar vulnerabilidades em dependências NuGet (incl. transitivas)
dotnet list SGEEP.Web/SGEEP.Web.sln package --vulnerable --include-transitive

# Criar uma nova migração EF Core
dotnet ef migrations add <NomeDaMigracao> \
  --project SGEEP.Infrastructure \
  --startup-project SGEEP.Web
```

O workflow [`.github/workflows/ci.yml`](.github/workflows/ci.yml) executa automaticamente `restore`, `build` (Release), `test` e auditoria de pacotes vulneráveis em cada *push* e *pull request* para `master`.

---

<div align="center">
  <sub>Desenvolvido para Escolas Profissionais · Interface baseada no sistema de design <a href="DESIGN.md">Cal-inspired</a></sub>
</div>
