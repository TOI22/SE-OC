```powershell
# Phase 5: Observability - SE-OC
$basePath = 'd:\repos\SE.Plugins\TOI22\SE-OC'
$paths = @(
    "$basePath\docker\grafana\provisioning\datasources",
    "$basePath\docker\grafana\provisioning\dashboards",
    "$basePath\docker\node-red",
    "$basePath\SEOC.Consumer"
)

foreach ($path in $paths) {
    New-Item -ItemType Directory -Force -Path $path | Out-Null
}

# 1. Grafana Datasources
$datasourcesYml = @"
apiVersion: 1

datasources:
  - name: TimescaleDB
    type: postgres
    access: proxy
    url: timescaledb:5432
    database: fleet
    user: postgres
    secureJsonData:
      password: postgres
    jsonData:
      sslmode: disable
      postgresVersion: 1500
  - name: Loki
    type: loki
    access: proxy
    url: http://loki:3100
    jsonData:
      maxLines: 1000
"@
$datasourcesYml | Out-File -FilePath "$basePath\docker\grafana\provisioning\datasources\datasources.yml" -Encoding UTF8

# 2. Grafana Dashboard Provider
$dashboardsYml = @"
apiVersion: 1

providers:
  - name: 'SE-OC Dashboards'
    orgId: 1
    folder: 'SE-OC'
    type: file
    disableDeletion: false
    updateIntervalSeconds: 10
    allowUiUpdates: true
    options:
      path: /etc/grafana/provisioning/dashboards
      foldersFromFilesStructure: true
"@
$dashboardsYml | Out-File -FilePath "$basePath\docker\grafana\provisioning\dashboards\dashboards.yml" -Encoding UTF8

# 3. Fleet Overview Dashboard
$fleetDashboard = @"
{
  "annotations": {
    "list": [
      {
        "builtIn": 1,
        "datasource": "-- Grafana --",
        "enable": true,
        "hide": true,
        "iconColor": "rgba(0, 211, 255, 1)",
        "name": "Annotations & Alerts",
        "type": "dashboard"
      }
    ]
  },
  "editable": true,
  "fiscalYearStartMonth": 0,
  "graphTooltip": 0,
  "id": null,
  "links": [],
  "panels": [
    {
      "datasource": {
        "type": "postgres",
        "uid": "TimescaleDB"
      },
      "fieldConfig": {
        "defaults": {
          "mappings": [],
          "thresholds": {
            "mode": "absolute",
            "steps": [
              {
                "color": "green",
                "value": null
              }
            ]
          }
        },
        "overrides": []
      },
      "gridPos": {
        "h": 8,
        "w": 12,
        "x": 0,
        "y": 0
      },
      "id": 1,
      "options": {
        "colorMode": "value",
        "graphMode": "area",
        "justifyMode": "auto",
        "orientation": "auto",
        "reduceOptions": {
          "calcs": [
            "lastNotNull"
          ],
          "fields": "",
          "values": false
        },
        "textMode": "auto"
      },
      "pluginVersion": "10.0.0",
      "targets": [
        {
          "format": "table",
          "group": [],
          "metricColumn": "none",
          "rawQuery": true,
          "rawSql": "SELECT count(*) AS active_fleets FROM fleet_metadata",
          "refId": "A",
          "select": [
            [
              {
                "params": [
                  "active_fleets"
                ],
                "type": "column"
              }
            ]
          ],
          "table": "fleet_metadata",
          "timeColumn": "created_at",
          "where": [
            {
              "type": "expression"
            }
          ]
        }
      ],
      "title": "Active Fleets",
      "type": "stat"
    },
    {
      "datasource": {
        "type": "loki",
        "uid": "Loki"
      },
      "gridPos": {
        "h": 8,
        "w": 12,
        "x": 12,
        "y": 0
      },
      "id": 2,
      "options": {
        "dedupStrategy": "none",
        "enableLogDetails": true,
        "prettifyLogMessage": true,
        "showCommonLabels": false,
        "showLabels": false,
        "showTime": true,
        "sortOrder": "Descending",
        "wrapLogMessage": true
      },
      "targets": [
        {
          "expr": "{source=\"pb\"} | logfmt",
          "refId": "A"
        }
      ],
      "title": "PB Logs",
      "type": "logs"
    },
    {
      "datasource": {
        "type": "postgres",
        "uid": "TimescaleDB"
      },
      "gridPos": {
        "h": 8,
        "w": 24,
        "x": 0,
        "y": 8
      },
      "id": 3,
      "options": {
        "legend": {
          "calcs": [],
          "displayMode": "list",
          "placement": "bottom"
        },
        "tooltip": {
          "mode": "multi",
          "sort": "desc"
        }
      },
      "targets": [
        {
          "format": "time_series",
          "group": [],
          "metricColumn": "none",
          "rawQuery": true,
          "rawSql": "SELECT time_bucket('5 minutes', timestamp) AS time, count(*) AS requests FROM telemetry WHERE timestamp > NOW() - INTERVAL '1 hour' GROUP BY time ORDER BY time",
          "refId": "A"
        }
      ],
      "title": "Telemetry Requests (5m)",
      "type": "timeseries"
    }
  ],
  "refresh": "10s",
  "schemaVersion": 39,
  "tags": [
    "se-oc",
    "fleet"
  ],
  "templating": {
    "list": []
  },
  "time": {
    "from": "now-6h",
    "to": "now"
  },
  "timepicker": {},
  "timezone": "",
  "title": "Fleet Overview",
  "uid": "fleet-overview",
  "version": 1
}
"@
$fleetDashboard | Out-File -FilePath "$basePath\docker\grafana\provisioning\dashboards\fleet_overview.json" -Encoding UTF8

# 4. LokiLogForwarderWorker.cs
$workerCs = @"
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SEOC.Consumer
{
    public class LokiLogForwarderWorker : BackgroundService
    {
        private readonly ILogger<LokiLogForwarderWorker> _logger;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly NatsConnection _natsConnection;
        private readonly string _lokiEndpoint;
        private const string SubjectPattern = "se.logs.pb.*";

        public LokiLogForwarderWorker(
            ILogger<LokiLogForwarderWorker> logger,
            IHttpClientFactory httpClientFactory,
            NatsConnection natsConnection,
            string lokiEndpoint = "http://loki:3100")
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
            _natsConnection = natsConnection ?? throw new ArgumentNullException(nameof(natsConnection));
            _lokiEndpoint = lokiEndpoint;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("LokiLogForwarderWorker starting with NATS subscription to {SubjectPattern}", SubjectPattern);

            await foreach (var msg in _natsConnection.SubscribeAsync<string>(SubjectPattern, cancellationToken: stoppingToken))
            {
                try
                {
                    await ForwardToLokiAsync(msg.Subject, msg.Data, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error forwarding log message from subject {Subject} to Loki", msg.Subject);
                }
            }

            _logger.LogInformation("LokiLogForwarderWorker stopped");
        }

        private async Task ForwardToLokiAsync(string subject, string message, CancellationToken cancellationToken)
        {
            var timestamp = DateTime.UtcNow;
            var labels = new Dictionary<string, string>
            {
                { "source", "pb" },
                { "subject", subject }
            };

            var stream = new MemoryStream();
            await JsonSerializer.SerializeAsync(stream, new
            {
                streams = new[]
                {
                    new
                    {
                        stream = labels,
                        values = new[]
                        {
                            new[]
                            {
                                timestamp.ToUnixEpochNanoSeconds().ToString(),
                                message
                            }
                        }
                    }
                }
            }, cancellationToken: cancellationToken);

            var content = new StringContent(
                Encoding.UTF8.GetString(stream.ToArray()),
                Encoding.UTF8,
                "application/json");

            var client = _httpClientFactory.CreateClient("LokiClient");
            var response = await client.PostAsync($"{_lokiEndpoint}/loki/api/v1/push", content, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning("Loki push failed with status {StatusCode}: {ErrorBody}", 
                    response.StatusCode, errorBody);
            }
        }
    }

    internal static class DateTimeExtensions
    {
        public static long ToUnixEpochNanoSeconds(this DateTime dateTime)
        {
            return new DateTimeOffset(dateTime).ToUnixTimeMilliseconds() * 1_000_000;
        }
    }
}
"@
$workerCs | Out-File -FilePath "$basePath\SEOC.Consumer\LokiLogForwarderWorker.cs" -Encoding UTF8

# 5. Node-RED Flow Stub
$nodeRedFlow = @"
[
    {
        "id": "fleet-overview-ui",
        "type": "tab",
        "label": "Fleet Controls",
        "disabled": false,
        "info": ""
    },
    {
        "id": "ui_tab_fleet",
        "type": "ui_tab",
        "name": "Fleet",
        "icon": "dashboard",
        "disabled": false,
        "hidden": false
    },
    {
        "id": "ui_group_control",
        "type": "ui_group",
        "name": "Control",
        "tab": "ui_tab_fleet",
        "order": 1,
        "disp": true,
        "width": "6",
        "collapse": false
    },
    {
        "id": "spawn_button",
        "type": "ui_button",
        "z": "fleet-overview-ui",
        "name": "Spawn Vehicle",
        "group": "ui_group_control",
        "order": 1,
        "width": 0,
        "height": 0,
        "passthru": false,
        "label": "Spawn",
        "tooltip": "Spawn a new PB",
        "color": "",
        "bgcolor": "",
        "icon": "",
        "payload": "{\"action\":\"spawn\"}",
        "payloadType": "json",
        "topic": "se.commands.spawn",
        "x": 140,
        "y": 120,
        "wires": [["spawn_output"]]
    },
    {
        "id": "pb_inject_button",
        "type": "ui_button",
        "z": "fleet-overview-ui",
        "name": "PB Inject",
        "group": "ui_group_control",
        "order": 2,
        "width": 0,
        "height": 0,
        "passthru": false,
        "label": "Inject PB Data",
        "tooltip": "Inject test data to PB",
        "color": "",
        "bgcolor": "",
        "icon": "",
        "payload": "{\"action\":\"inject\"}",
        "payloadType": "json",
        "topic": "se.commands.pb.inject",
        "x": 140,
        "y": 200,
        "wires": [["pb_inject_output"]]
    },
    {
        "id": "spawn_output",
        "type": "debug",
        "z": "fleet-overview-ui",
        "name": "Spawn Output",
        "active": true,
        "tosidebar": true,
        "console": false,
        "tostatus": false,
        "complete": "payload",
        "targetType": "msg",
        "statusVal": "",
        "statusType": "auto",
        "x": 360,
        "y": 120,
        "wires": []
    },
    {
        "id": "pb_inject_output",
        "type": "debug",
        "z": "fleet-overview-ui",
        "name": "PB Inject Output",
        "active": true,
        "tosidebar": true,
        "console": false,
        "tostatus": false,
        "complete": "payload",
        "targetType": "msg",
        "statusVal": "",
        "statusType": "auto",
        "x": 360,
        "y": 200,
        "wires": []
    }
]
"@
$nodeRedFlow | Out-File -FilePath "$basePath\docker\node-red\flows.json" -Encoding UTF8

Write-Host "Phase 5 files generated successfully in $basePath"
```
