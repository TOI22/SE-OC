# SE-OC V2: System Engine & Operator Console

Infrastructure pipeline for Space Engineers telemetry collection, scripting control, and game automation.

## Project Structure

* **`SEOC.Shared`** (.NET Standard 2.0): Common data transfer objects, commands, and NATS helpers.
* **`SEOC.Plugin`** (.NET 4.8): In-game Space Engineers plugin. Subscribes to commands, executes them on the game thread, and streams grid telemetry.
* **`SEOC.Consumer`** (.NET 8): Background telemetry processor. Stores grid updates in TimescaleDB and forwards game logs to Loki.
* **`SEOC.Gateway`** (.NET 8): ASP.NET Core REST API for game orchestrators, exposing endpoints for spawns, scripts execution, and querying grid details.
* **`SEOC.Tests`** (.NET 8): NUnit test project containing the integration testing SDK harness.

---

## Getting Started

### Prerequisites
* Docker Desktop
* .NET SDK 8.0

### Run Environment
We have created a helper PowerShell script to spin up the entire infrastructure (NATS, PostgreSQL/TimescaleDB, Grafana, Loki, Node-RED) and launch the background services:

```powershell
.\scripts\run_all.ps1
```

Once running, the environment components are accessible at:
* **Gateway API & Swagger**: [http://localhost:5021/swagger](http://localhost:5021/swagger)
* **Grafana Dashboards**: [http://localhost:3000](http://localhost:3000)
* **Node-RED UI Flow**: [http://localhost:1880](http://localhost:1880)

---

## API Authorization

The Gateway requires authorization via the `X-API-KEY` HTTP header. 
* Default Developer API Key: **`seoc-dev-key-2024`** (configured in `appsettings.json`).

**Example Healthcheck Query:**
```bash
curl -H "X-API-KEY: seoc-dev-key-2024" http://localhost:5021/api/v2/health
```

---

## Known Nuances & Security Suppressions

### MessagePack 2.5.192 Security Audits
You might notice that NuGet audit warnings (`NU1901`-`NU1904`) for `MessagePack` are suppressed. 

* **Why?** Version `2.5.192` is required to ensure compatibility with **.NET Framework 4.8** inside Space Engineers while sharing the serialization engine with other .NET 8 services.
* **How it's handled:** The warnings are globally suppressed via the root [Directory.Build.props](file:///d:/repos/SE.Plugins/TOI22/SE-OC/Directory.Build.props).
