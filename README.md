# Dive Center Manager

[![CI](https://github.com/hakanberat/Dive-Center-Manager/actions/workflows/ci.yml/badge.svg)](https://github.com/hakanberat/Dive-Center-Manager/actions/workflows/ci.yml)

A production-oriented, full-stack scuba diving center management system built with C#, .NET 10, ASP.NET Core MVC, Dapper, and Microsoft SQL Server.

The platform brings operational management, reservations, resource allocation, financial transactions, reporting, and user administration together in a single responsive web application.

## Features

- Operational and financial dashboards
- Reservation management and calendar
- Boat capacity and availability validation
- Staff scheduling and resource conflict prevention
- Dive site and activity management
- Boat, staff, and equipment management
- Operational role management
- Multi-currency income and expense tracking
- Historical reservation price snapshots
- Operational and financial reporting
- Administrator setup and user management
- Role-based access control

## Technology Stack

| Layer | Technologies |
|---|---|
| Backend | C#, .NET 10, ASP.NET Core MVC |
| Frontend | Razor Views, Bootstrap, JavaScript, CSS |
| Data Access | Dapper, Microsoft.Data.SqlClient |
| Database | SQL Server 2022 and 2025 |
| Authentication | Cookie Authentication, ASP.NET Core PasswordHasher |
| Testing | xUnit, Integration Testing, Coverlet |
| Containerization | Docker, Docker Compose |
| CI/CD | GitHub Actions, GitHub Container Registry |
| Infrastructure | Ubuntu Server, Caddy, Tailscale, systemd |
| Security | TLS, PFX, Image Attestation, Trivy |

## System Architecture

```mermaid
flowchart TD
    Client[Web Browser] --> HTTPS[HTTPS / Tailscale]
    HTTPS --> Proxy[Caddy Reverse Proxy]
    Proxy --> Web[ASP.NET Core MVC Container]
    Web --> Auth[Authentication and Authorization]
    Web --> Services[Business Logic and Services]
    Services --> Dapper[Dapper]
    Dapper --> SQL[(SQL Server)]
    Web --> Keys[(Encrypted Data Protection Keys)]
    SQL --> Backup[Verified Database Backups]
    Monitor[Health Monitoring] --> Web
```

The application separates HTTP controllers, business services, data access, models, and presentation logic. Database constraints and transactional operations complement application-level validation.

## Application Modules

| Module | Functionality |
|---|---|
| Dashboard | Operational and financial overview |
| Reservations | Booking management and status transitions |
| Calendar | Monthly reservation planning |
| Activities | Diving activities and pricing |
| Dive Sites | Location and dive site information |
| Boats | Capacity and resource allocation |
| Staff | Personnel and operational roles |
| Equipment | Equipment inventory management |
| Currencies | Multi-currency configuration |
| Transactions | Income and expense management |
| Reports | Operational and financial analysis |
| Users | Authentication and authorization management |

## User Roles

### Administrator

Full access to operational modules, financial management, reporting, reference data, and application user administration.

### Standard User

Access to reservation and calendar workflows.

Operational roles such as Instructor, Divemaster, and Captain are separate from application authorization roles.

## Database Management

The database is managed through versioned SQL scripts and dedicated installation tools.

| Migration | Purpose |
|---|---|
| 001_CreateDatabase.sql | Database creation |
| 002_CreateSchema.sql | Tables and relationships |
| 003_SeedData.sql | Required reference data |
| 004_SecurityAndIntegrityConstraints.sql | Security and integrity constraints |

Database management capabilities include:

- Idempotent migration execution
- SHA-256 migration checksum verification
- Schema history tracking
- Database structure verification
- Backup and restore utilities
- Protected database reset operations
- Transactional data integrity
- Database-level resource conflict prevention

Only reference data is seeded. No default administrator accounts, customer records, reservations, or financial transactions are included.

## Security

- Password hashing using ASP.NET Core PasswordHasher
- Secure, HttpOnly authentication cookies
- Server-side role-based authorization
- Global antiforgery validation
- Authentication rate limiting
- Session invalidation and security version validation
- Parameterized SQL queries
- Last-active-administrator protection
- Transactional reservation conflict prevention
- TLS-encrypted SQL Server connections
- SQL certificate validation
- Least-privilege database credentials
- Trusted reverse proxy configuration
- HSTS and security response headers
- Certificate-encrypted Data Protection keys
- Non-root application containers
- Read-only container filesystem
- External secret management
- Dependency vulnerability auditing

Production credentials, private keys, certificates, operational databases, and backups are excluded from source control.

## Project Structure

```text
Dive-Center-Manager/
|-- .github/workflows/
|-- Controllers/
|-- Data/
|-- Database/
|   |-- Tools/
|   |-- Migration scripts
|   |-- PowerShell management tools
|   `-- VerifyDatabase.sql
|-- Health/
|-- Models/
|-- Services/
|-- Tests/
|-- ViewModels/
|-- Views/
|-- wwwroot/
|-- Dockerfile
|-- compose.yaml
|-- Directory.Build.props
|-- global.json
|-- packages.lock.json
`-- DiveCenterManager.csproj
```

## Getting Started

### Prerequisites

- .NET 10 SDK compatible with global.json
- Microsoft SQL Server 2022 or 2025
- PowerShell 5.1 or later
- Docker and Docker Compose for containerized deployment

### Clone and Build

```powershell
git clone https://github.com/hakanberat/Dive-Center-Manager.git
cd Dive-Center-Manager

dotnet restore Tests/DiveCenterManager.Tests.csproj --locked-mode
dotnet build DiveCenterManager.csproj --configuration Release --no-restore
```

### Database Installation

Configure an administrative SQL connection targeting the master database. The SQL Server certificate must be trusted by the client.

```powershell
$env:DCM_DATABASE_ADMIN_CONNECTION = 'Server=localhost\SQLEXPRESS;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=False'

powershell -NoProfile -ExecutionPolicy Bypass -File .\Database\Install-Database.ps1 -DatabaseName DiveCenterDb
```

### Run Locally

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'

$env:ConnectionStrings__DefaultConnection = 'Server=localhost\SQLEXPRESS;Database=DiveCenterDb;Integrated Security=True;Encrypt=False'

dotnet run --project DiveCenterManager.csproj --launch-profile http
```

Open:

http://localhost:5098/Account/Setup

Create the initial administrator account. No default administrator credentials are provided.

## Automated Testing

The application includes 25 automated unit and SQL Server integration tests covering:

- Database installation and migrations
- Database backup and restoration
- Authentication and authorization
- CSRF protection
- Authentication rate limiting
- Session invalidation
- Initial administrator concurrency
- Last-administrator protection
- Reservation concurrency
- Boat capacity validation
- Reservation status transitions
- Historical price snapshots
- Financial transaction validation
- Production configuration
- Application health checks

### Run Tests

```powershell
dotnet test Tests/DiveCenterManager.Tests.csproj `
  --configuration Release `
  --results-directory TestResults/Runs/local `
  --logger 'trx;LogFileName=tests.trx' `
  --collect 'XPlat Code Coverage'
```

Integration tests use isolated SQL Server test databases with restricted naming and connection rules. Production databases are not used for automated tests.

### Verified Results

| Validation | Result |
|---|---|
| SQL Server 2022 | 25/25 passed |
| SQL Server 2025 | 25/25 passed |
| GitHub Actions | 25/25 passed |
| Release Build | Successful |
| Docker Build | Successful |
| Line Coverage | 41.66% |
| Branch Coverage | 30.43% |
| Database Restore Test | Successful |

## Docker Deployment

The multi-stage Dockerfile provides separate targets for the application and database management tool.

Prepare the external configuration and secret files described in .env.example before starting the containers.

```bash
docker compose build --pull

docker compose up -d sql

docker compose --profile tools run --rm database-tool
```

Provision a restricted application database login and configure its connection string before starting the application.

```bash
docker compose up -d app

docker compose ps
```

Database migrations are performed explicitly rather than automatically during application startup.

## Continuous Integration and Deployment

```mermaid
flowchart TD
    Push[Git Push] --> CI[GitHub Actions CI]
    CI --> Audit[Dependency Security Audit]
    Audit --> Build[Release Build]
    Build --> Tests[Automated Tests]
    Tests --> Docker[Docker Image Build]
    Docker --> GHCR[GitHub Container Registry]
    GHCR --> Attestation[Image Attestation]
    Attestation --> Verify[Server-side Verification]
    Verify --> Scan[Trivy Security Gate]
    Scan --> Backup[Database Backup]
    Backup --> Deploy[Production Deployment]
    Deploy --> Health[Health Checks]
    Health -->|Healthy| Success[Release Active]
    Health -->|Failure| Rollback[Container Rollback]
```

### Continuous Integration

GitHub Actions runs on pushes and pull requests targeting main.

- Locked dependency restoration
- NuGet vulnerability auditing
- Release compilation
- Isolated SQL Server integration testing
- Code coverage collection
- Application publishing
- Docker image building
- Test artifact retention

### Container Registry

Successful main-branch builds publish commit-specific Docker images to GitHub Container Registry and generate build provenance attestations.

Container package:

https://github.com/hakanberat/Dive-Center-Manager/pkgs/container/dive-center-manager

### Continuous Deployment

The Ubuntu deployment environment uses a host-managed systemd service and timer.

The deployment mechanism checks for successful CI runs, verifies commit-specific image provenance, scans candidate images for vulnerabilities, creates a database backup, and validates the application after deployment.

The previous application container is retained for rollback.

Database changes require explicit review and manual deployment. Automatic application rollback does not automatically restore the database.

Host-specific deployment scripts and credentials are maintained outside this public repository.

## Production Infrastructure

The application has been deployed to an Ubuntu Server environment using:

- Docker containerization
- Shared SQL Server 2022 Express infrastructure
- Separate application database and restricted database login
- Isolated Docker networks
- Caddy reverse proxy
- HTTPS and Tailscale private access
- UFW firewall
- Persistent, certificate-encrypted Data Protection keys
- Automated database backup
- Health monitoring
- Image provenance verification
- Host-managed Continuous Deployment

The SQL Server database port is not published externally.

## Health Monitoring

| Endpoint | Purpose |
|---|---|
| /health/live | Application liveness |
| /health/ready | SQL Server readiness |

Production health monitoring checks the application container, database connectivity, reverse proxy, and HTTPS every five minutes.

## Backup and Disaster Recovery

The production environment performs daily database backups with:

- SQL Server COPY_ONLY backups
- SQL CHECKSUM verification
- RESTORE VERIFYONLY
- SHA-256 file integrity verification
- Restricted backup file permissions
- Verified restoration to an isolated SQL Server container
- DBCC CHECKDB integrity validation
- Automatic pre-deployment backups

Backup retention and off-host storage should be configured according to operational requirements.

## Vulnerability Assessment

Container images are assessed using Trivy.

At the time of the initial production assessment, no HIGH or CRITICAL vulnerabilities were detected in the application and database tool images.

Third-party infrastructure images are assessed separately and require ongoing security maintenance.

## Author

**Hakan Berat Demircan**

GitHub: https://github.com/hakanberat
