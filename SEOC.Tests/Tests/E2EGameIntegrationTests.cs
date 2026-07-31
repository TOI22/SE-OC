using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using WorldManager.Client;

namespace SEOC.Tests.Tests
{
    [TestFixture]
    public class E2EGameIntegrationTests
    {
        private IWorldManagerClient _worldManagerClient;
        private HttpClient _httpClient;
        private string _savesDirectory;
        private string _blueprintsDirectory;
        private string _sourceTemplatePath;
        private string _sourceBlueprintsPath;
        private string _destinationTemplatePath;
        private string _testWorldName = "EmptyWorldForTests_NoAutosave_WithPB_NoMods";

        [OneTimeSetUp]
        public async Task OneTimeSetUp()
        {
            // Initialize WorldManager configuration
            var config = new WorldManagerConfig
            {
                GameExecutablePath = @"D:\SteamLibrary\steamapps\common\SpaceEngineers\Bin64\SpaceEngineersLauncher.exe",
                LaunchArguments = @"-plugin ""d:\repos\SE.Plugins\TOI22\WorldManager\WorldManager.Plugin\bin\Debug\net48\WorldManager.Plugin.dll"" ""d:\repos\SE.Plugins\TOI22\SE-OC\SEOC.Plugin\bin\Debug\net48\SEOC.Plugin.dll"""
            };

            _worldManagerClient = WorldManagerClientFactory.Create(config);

            // Clean up stale state from previous runs
            var wmDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SpaceEngineers", "WorldManager");
            try { File.Delete(Path.Combine(wmDir, "status.json")); } catch { }
            var cmdsDir = Path.Combine(wmDir, "commands");
            if (Directory.Exists(cmdsDir))
                foreach (var f in Directory.GetFiles(cmdsDir, "*.json"))
                    try { File.Delete(f); } catch { }

            // Setup directories
            _savesDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SpaceEngineers", "Saves", "76561199017018740");
            _blueprintsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SpaceEngineers", "Blueprints", "local");

            _sourceTemplatePath = Path.GetFullPath(
                Path.Combine(AppContext.BaseDirectory, "../../../../test_assets/Saves/EmptyWorldForTests_NoAutosave_WithPB_NoMods"));
            _sourceBlueprintsPath = Path.GetFullPath(
                Path.Combine(AppContext.BaseDirectory, "../../../../test_assets/Blueprints"));

            _destinationTemplatePath = Path.Combine(_savesDirectory, _testWorldName);

            // Clear and recreate destination save path
            if (Directory.Exists(_destinationTemplatePath))
            {
                Directory.Delete(_destinationTemplatePath, true);
            }
            Directory.CreateDirectory(_destinationTemplatePath);

            // Copy test world template
            CopyDirectory(_sourceTemplatePath, _destinationTemplatePath);

            // Copy blueprints
            CopyDirectory(Path.Combine(_sourceBlueprintsPath, "TestGrid_44Types"),
                Path.Combine(_blueprintsDirectory, "TestGrid_44Types"));
            CopyDirectory(Path.Combine(_sourceBlueprintsPath, "TinyTestMissile V0.1"),
                Path.Combine(_blueprintsDirectory, "TinyTestMissile V0.1"));

            // Initialize HttpClient
            _httpClient = new HttpClient();
            _httpClient.BaseAddress = new Uri("http://localhost:5021");
            _httpClient.DefaultRequestHeaders.Add("X-API-KEY", "seoc-dev-key-2024");

            // Start game if not running
            if (!_worldManagerClient.IsGameRunning())
            {
                _worldManagerClient.OpenGame();
            }

            // Wait for main menu
            if (!await _worldManagerClient.WaitForMainMenu(180000))
            {
                throw new Exception("Failed to reach main menu within 3 minutes.");
            }

            // Load the world by writing command directly
            LoadWorld();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            // Unload world
            UnloadWorld();

            _worldManagerClient.CloseGame();
            _httpClient?.Dispose();
        }

        [Test]
        public async Task Test_TestGrid_44Types_Workflow()
        {
            var commandId = Guid.NewGuid();
            var spawnCommand = new
            {
                CommandId = commandId,
                Blueprint = "TestGrid_44Types",
                DisplayName = "TestGrid_44Types",
                Position = new { X = 0, Y = 0, Z = 0 }
            };

            // Spawn
            var spawnResponse = await _httpClient.PostAsJsonAsync("/api/v2/spawn", spawnCommand);
            Assert.That(spawnResponse.IsSuccessStatusCode, Is.True, "Failed to spawn TestGrid_44Types");

            // Inject script
            var scriptPayload = new
            {
                scriptCode = "public void Main(string argument) { Echo(\"TestGrid_44Types run success\"); }"
            };
            var scriptResponse = await _httpClient.PutAsJsonAsync("/api/v2/grids/TestGrid_44Types/script", scriptPayload);
            Assert.That(scriptResponse.IsSuccessStatusCode, Is.True, "Failed to inject script");

            // Run script
            var runResponse = await _httpClient.PostAsync("/api/v2/grids/TestGrid_44Types/run", null);
            Assert.That(runResponse.IsSuccessStatusCode, Is.True, "Failed to run script");

            // Clean up
            var deleteResponse = await _httpClient.DeleteAsync("/api/v2/grids/TestGrid_44Types");
            Assert.That(deleteResponse.IsSuccessStatusCode, Is.True, "Failed to despawn grid");
        }

        [Test]
        public async Task Test_TinyTestMissile_Workflow()
        {
            var commandId = Guid.NewGuid();
            var spawnCommand = new
            {
                CommandId = commandId,
                Blueprint = "TinyTestMissile V0.1",
                DisplayName = "TinyTestMissile V0.1",
                Position = new { X = 0, Y = 0, Z = 0 }
            };

            // Spawn
            var spawnResponse = await _httpClient.PostAsJsonAsync("/api/v2/spawn", spawnCommand);
            Assert.That(spawnResponse.IsSuccessStatusCode, Is.True, "Failed to spawn TinyTestMissile V0.1");

            // Inject script
            var scriptPayload = new
            {
                scriptCode = "public void Main(string argument) { Echo(\"TinyTestMissile V0.1 run success\"); }"
            };
            var scriptResponse = await _httpClient.PutAsJsonAsync("/api/v2/grids/TinyTestMissile%20V0.1/script", scriptPayload);
            Assert.That(scriptResponse.IsSuccessStatusCode, Is.True, "Failed to inject script");

            // Run script
            var runResponse = await _httpClient.PostAsync("/api/v2/grids/TinyTestMissile%20V0.1/run", null);
            Assert.That(runResponse.IsSuccessStatusCode, Is.True, "Failed to run script");

            // Clean up
            var deleteResponse = await _httpClient.DeleteAsync("/api/v2/grids/TinyTestMissile%20V0.1");
            Assert.That(deleteResponse.IsSuccessStatusCode, Is.True, "Failed to despawn grid");
        }

        private void LoadWorld()
        {
            var commandsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SpaceEngineers", "WorldManager", "commands");
            Directory.CreateDirectory(commandsDir);

            var commandFile = Path.Combine(commandsDir, $"{Guid.NewGuid()}.json");
            var commandJson = $@"{{ ""CommandType"": ""load"", ""WorldPath"": ""{_destinationTemplatePath.Replace(@"\", @"\\")}"" }}";
            File.WriteAllText(commandFile, commandJson);

            // Wait for world to load
            var timeout = DateTime.UtcNow.AddSeconds(120);
            while (DateTime.UtcNow < timeout)
            {
                if (_worldManagerClient.IsWorldLoaded())
                {
                    return;
                }
                Thread.Sleep(1000);
            }
            throw new Exception("Failed to load world within 2 minutes.");
        }

        private void UnloadWorld()
        {
            var commandsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SpaceEngineers", "WorldManager", "commands");
            Directory.CreateDirectory(commandsDir);

            var commandFile = Path.Combine(commandsDir, $"{Guid.NewGuid()}.json");
            var commandJson = @"{ ""CommandType"": ""unload"" }";
            File.WriteAllText(commandFile, commandJson);

            // Wait a moment for command to be processed
            Thread.Sleep(5000);
        }

        private static void CopyDirectory(string sourceDir, string destinationDir)
        {
            if (!Directory.Exists(sourceDir))
            {
                throw new DirectoryNotFoundException($"Source directory not found: {sourceDir}");
            }

            Directory.CreateDirectory(destinationDir);

            foreach (var file in Directory.GetFiles(sourceDir))
            {
                var destFile = Path.Combine(destinationDir, Path.GetFileName(file));
                File.Copy(file, destFile, true);
            }

            foreach (var subDir in Directory.GetDirectories(sourceDir))
            {
                var destSubDir = Path.Combine(destinationDir, Path.GetFileName(subDir));
                CopyDirectory(subDir, destSubDir);
            }
        }
    }
}
