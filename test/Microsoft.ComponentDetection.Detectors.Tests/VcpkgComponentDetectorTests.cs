#nullable disable
namespace Microsoft.ComponentDetection.Detectors.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.ComponentDetection.Common.DependencyGraph;
using Microsoft.ComponentDetection.Contracts;
using Microsoft.ComponentDetection.Contracts.TypedComponent;
using Microsoft.ComponentDetection.Detectors.Vcpkg;
using Microsoft.ComponentDetection.TestsUtilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

[TestClass]
[TestCategory("Governance/All")]
[TestCategory("Governance/ComponentDetection")]
public class VcpkgComponentDetectorTests
{
    private const string ManifestAttributionSbom = """
        {
          "packages": [
            {
              "name": "test-port",
              "SPDXID": "SPDXRef-port",
              "versionInfo": "1.0.0#0"
            }
          ]
        }
        """;

    private readonly DetectorTestUtilityBuilder<VcpkgComponentDetector> detectorTestUtility = new();

    private readonly Mock<ICommandLineInvocationService> mockCommandLineInvocationService;
    private readonly Mock<IEnvironmentVariableService> mockEnvironmentVariableService;

    public VcpkgComponentDetectorTests()
    {
        this.mockCommandLineInvocationService = new Mock<ICommandLineInvocationService>();
        this.detectorTestUtility.AddServiceMock(this.mockCommandLineInvocationService);

        this.mockEnvironmentVariableService = new Mock<IEnvironmentVariableService>();
        this.detectorTestUtility.AddServiceMock(this.mockEnvironmentVariableService);

        var componentRecorder = new ComponentRecorder(enableManualTrackingOfExplicitReferences: false);
        this.detectorTestUtility.WithScanRequest(
            new ScanRequest(
                new DirectoryInfo(Path.GetTempPath()),
                null,
                null,
                new Dictionary<string, string>(),
                null,
                componentRecorder));
    }

    [TestMethod]
    public async Task TestNlohmannAsync()
    {
        var spdxFile = @"{
    ""SPDXID"": ""SPDXRef - DOCUMENT"",
    ""documentNamespace"":
        ""https://spdx.org/spdxdocs/nlohmann-json-x64-linux-3.10.4-78c7f190-b402-44d1-a364-b9ac86392b84"",
    ""name"": ""nlohmann-json:x64-linux@3.10.4 69dcfc6886529ad2d210f71f132d743672a7e65d2c39f53456f17fc5fc08b278"",
    ""packages"": [
        {
            ""name"": ""nlohmann-json"",
            ""SPDXID"": ""SPDXRef-port"",
            ""versionInfo"": ""3.10.4#5"",
            ""downloadLocation"": ""git+https://github.com/Microsoft/vcpkg#ports/nlohmann-json"",
            ""homepage"": ""https://github.com/nlohmann/json"",
            ""licenseConcluded"": ""NOASSERTION"",
            ""licenseDeclared"": ""NOASSERTION"",
            ""copyrightText"": ""NOASSERTION"",
            ""description"": ""JSON for Modern C++"",
            ""comment"": ""This is the port (recipe) consumed by vcpkg.""
        }
    ]
}";
        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile("vcpkg.spdx.json", spdxFile)
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);

        var detectedComponents = componentRecorder.GetDetectedComponents();
        var components = detectedComponents.ToList();
        var sbomComponent = (VcpkgComponent)components.FirstOrDefault()?.Component;

        sbomComponent.Should().NotBeNull();

        components.Should().ContainSingle();
        sbomComponent.Id.Should().Be("git+https://github.com/Microsoft/vcpkg#ports/nlohmann-json : nlohmann-json 3.10.4#5 - Vcpkg");
        sbomComponent.Name.Should().Be("nlohmann-json");
        sbomComponent.Version.Should().Be("3.10.4");
        sbomComponent.PortVersion.Should().Be(5);
        sbomComponent.SPDXID.Should().Be("SPDXRef-port");
        sbomComponent.DownloadLocation.Should().Be("git+https://github.com/Microsoft/vcpkg#ports/nlohmann-json");
        sbomComponent.PackageUrl.ToString().Should().Be("pkg:vcpkg/nlohmann-json@3.10.4?port_version=5");
    }

    [TestMethod]
    public async Task TestTinyxmlAndResourceAsync()
    {
        var spdxFile = @"{
    ""SPDXID"": ""SPDXRef - DOCUMENT"",
    ""documentNamespace"":
        ""https://spdx.org/spdxdocs/tinyxml2-x64-linux-9.0.0-c99e4f03-5275-458b-8a69-b5f8dfa45f18"",
    ""name"": ""tinyxml2:x64-linux@9.0.0 5c7679507def92c5c71df44aec08a90a5c749f7f805b3f0e8e70f5e8a5b1b8d0"",
    ""packages"": [
        {
            ""name"": ""tinyxml2:x64-linux"",
            ""SPDXID"": ""SPDXRef-binary"",
            ""versionInfo"": ""5c7679507def92c5c71df44aec08a90a5c749f7f805b3f0e8e70f5e8a5b1b8d0"",
            ""downloadLocation"": ""NONE"",
            ""licenseConcluded"": ""NOASSERTION"",
            ""licenseDeclared"": ""NOASSERTION"",
            ""copyrightText"": ""NOASSERTION"",
            ""comment"": ""This is a binary package built by vcpkg.""
        },
        {
            ""SPDXID"": ""SPDXRef-resource-1"",
            ""name"": ""leethomason/tinyxml2"",
            ""downloadLocation"": ""git+https://github.com/leethomason/tinyxml2@9.0.0"",
            ""licenseConcluded"": ""NOASSERTION"",
            ""licenseDeclared"": ""NOASSERTION"",
            ""copyrightText"": ""NOASSERTION"",
            ""checksums"": [
                {
                    ""algorithm"": ""SHA512"",
                    ""checksumValue"": ""9c5ce8131984690df302ca3e32314573b137180ed522c92fd631692979c942372a28f697fdb3d5e56bcf2d3dc596262b724d088153f3e1d721c9536f2a883367""
                }
            ]
        }
    ]
}";
        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile("vcpkg.spdx.json", spdxFile)
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);

        var detectedComponents = componentRecorder.GetDetectedComponents();
        var components = detectedComponents.ToList();

        components.Should().HaveCount(2);
        var sbomComponent = (VcpkgComponent)components.FirstOrDefault(c => ((VcpkgComponent)c?.Component).SPDXID.Equals("SPDXRef-binary")).Component;
        sbomComponent.Should().NotBeNull();
        sbomComponent.Id.Should().Be("tinyxml2:x64-linux 5c7679507def92c5c71df44aec08a90a5c749f7f805b3f0e8e70f5e8a5b1b8d0 - Vcpkg");
        sbomComponent.Name.Should().Be("tinyxml2:x64-linux");
        sbomComponent.Version.Should().Be("5c7679507def92c5c71df44aec08a90a5c749f7f805b3f0e8e70f5e8a5b1b8d0");
        sbomComponent.SPDXID.Should().Be("SPDXRef-binary");
        sbomComponent.DownloadLocation.Should().Be("NONE");

        sbomComponent = (VcpkgComponent)components.FirstOrDefault(c => ((VcpkgComponent)c.Component).SPDXID.Equals("SPDXRef-resource-1")).Component;
        sbomComponent.Id.Should().Be("git+https://github.com/leethomason/tinyxml2 : leethomason/tinyxml2 9.0.0 - Vcpkg");
        sbomComponent.Name.Should().Be("leethomason/tinyxml2");
        sbomComponent.Version.Should().Be("9.0.0");
        sbomComponent.SPDXID.Should().Be("SPDXRef-resource-1");
        sbomComponent.DownloadLocation.Should().Be("git+https://github.com/leethomason/tinyxml2");
    }

    [TestMethod]
    public async Task TestResourceWithSlashInNameProducesValidPackageUrlAsync()
    {
        var spdxFile = """
            {
                "SPDXID": "SPDXRef-DOCUMENT",
                "documentNamespace": "https://spdx.org/spdxdocs/brotli-x64-windows",
                "name": "brotli:x64-windows@1.0.9",
                "packages": [
                    {
                        "name": "brotli",
                        "SPDXID": "SPDXRef-port",
                        "versionInfo": "1.0.9#0",
                        "downloadLocation": "git+https://github.com/Microsoft/vcpkg#ports/brotli",
                        "licenseConcluded": "NOASSERTION",
                        "licenseDeclared": "NOASSERTION",
                        "copyrightText": "NOASSERTION"
                    },
                    {
                        "SPDXID": "SPDXRef-resource-1",
                        "name": "google/brotli",
                        "downloadLocation": "git+https://github.com/google/brotli@1.0.9",
                        "licenseConcluded": "NOASSERTION",
                        "licenseDeclared": "NOASSERTION",
                        "copyrightText": "NOASSERTION"
                    }
                ]
            }
            """;
        var (scanResult, componentRecorder) = await this
            .detectorTestUtility.WithFile("vcpkg.spdx.json", spdxFile)
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);

        var detectedComponents = componentRecorder.GetDetectedComponents();
        var components = detectedComponents.ToList();

        components.Should().HaveCount(2);

        var resourceComponent = (VcpkgComponent)components
                .First(c => ((VcpkgComponent)c.Component).SPDXID == "SPDXRef-resource-1")
                .Component;
        resourceComponent.Name.Should().Be("google/brotli");
        resourceComponent.Version.Should().Be("1.0.9");

        // This was the bug: names with slashes caused MalformedPackageUrlException
        var purl = resourceComponent.PackageUrl;
        purl.Should().NotBeNull();
        purl.ToString().Should().Contain("vcpkg");
        purl.ToString().Should().Contain("brotli");
    }

    [TestMethod]
    public async Task TestBlankJsonAsync()
    {
        var spdxFile = "{}";

        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile("vcpkg.spdx.json", spdxFile)
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);

        var detectedComponents = componentRecorder.GetDetectedComponents();
        var components = detectedComponents.ToList();
        components.Should().BeEmpty();
    }

    [TestMethod]
    public async Task TestInvalidFileAsync()
    {
        var spdxFile = "invalidspdxfile";

        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile("vcpkg.spdx.json", spdxFile)
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);

        var detectedComponents = componentRecorder.GetDetectedComponents();
        var components = detectedComponents.ToList();
        components.Should().BeEmpty();
    }

    [TestMethod]
    public async Task TestEmptyManifestInfoAsync()
    {
        var spdxFile = @"{
    ""SPDXID"": ""SPDXRef - DOCUMENT"",
    ""documentNamespace"":
        ""https://spdx.org/spdxdocs/nlohmann-json-x64-linux-3.10.4-78c7f190-b402-44d1-a364-b9ac86392b84"",
    ""name"": ""nlohmann-json:x64-linux@3.10.4 69dcfc6886529ad2d210f71f132d743672a7e65d2c39f53456f17fc5fc08b278"",
    ""packages"": [
        {
            ""name"": ""nlohmann-json"",
            ""SPDXID"": ""SPDXRef-port"",
            ""versionInfo"": ""3.10.4#5"",
            ""downloadLocation"": ""git+https://github.com/Microsoft/vcpkg#ports/nlohmann-json"",
            ""homepage"": ""https://github.com/nlohmann/json"",
            ""licenseConcluded"": ""NOASSERTION"",
            ""licenseDeclared"": ""NOASSERTION"",
            ""copyrightText"": ""NOASSERTION"",
            ""description"": ""JSON for Modern C++"",
            ""comment"": ""This is the port (recipe) consumed by vcpkg.""
        }
    ]
}";

        // Empty manifest-info.json should not cause an exception
        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile(CrossPlatformPath(Path.GetFullPath("vcpkg_installed\\packageLocation\\vcpkg.spdx.json")), spdxFile)
            .WithFile(CrossPlatformPath(Path.GetFullPath("vcpkg_installed\\vcpkg\\manifest-info.json")), string.Empty)
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);

        var detectedComponents = componentRecorder.GetDetectedComponents();
        detectedComponents.Should().NotBeEmpty();
    }

    [TestMethod]
    public async Task TestInvalidManifestInfoAsync()
    {
        var spdxFile = @"{
    ""SPDXID"": ""SPDXRef - DOCUMENT"",
    ""documentNamespace"":
        ""https://spdx.org/spdxdocs/nlohmann-json-x64-linux-3.10.4-78c7f190-b402-44d1-a364-b9ac86392b84"",
    ""name"": ""nlohmann-json:x64-linux@3.10.4 69dcfc6886529ad2d210f71f132d743672a7e65d2c39f53456f17fc5fc08b278"",
    ""packages"": [
        {
            ""name"": ""nlohmann-json"",
            ""SPDXID"": ""SPDXRef-port"",
            ""versionInfo"": ""3.10.4#5"",
            ""downloadLocation"": ""git+https://github.com/Microsoft/vcpkg#ports/nlohmann-json"",
            ""homepage"": ""https://github.com/nlohmann/json"",
            ""licenseConcluded"": ""NOASSERTION"",
            ""licenseDeclared"": ""NOASSERTION"",
            ""copyrightText"": ""NOASSERTION"",
            ""description"": ""JSON for Modern C++"",
            ""comment"": ""This is the port (recipe) consumed by vcpkg.""
        }
    ]
}";

        // Invalid JSON in manifest-info.json should not cause an exception
        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile(CrossPlatformPath(Path.GetFullPath("vcpkg_installed\\packageLocation\\vcpkg.spdx.json")), spdxFile)
            .WithFile(CrossPlatformPath(Path.GetFullPath("vcpkg_installed\\vcpkg\\manifest-info.json")), "invalid json content")
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);

        var detectedComponents = componentRecorder.GetDetectedComponents();
        detectedComponents.Should().NotBeEmpty();
    }

    [TestMethod]
    [DataRow("vcpkg_installed\\manifest-info.json", "vcpkg.json")]
    [DataRow("vcpkg_installed\\vcpkg\\manifest-info.json", "vcpkg.json")]
    [DataRow("bad_location\\manifest-info.json", "vcpkg_installed\\packageLocation\\vcpkg.spdx.json")]
    public async Task TestVcpkgManifestFileAsync(string manifestPath, string pathToVcpkg)
    {
        var t_pathToVcpkg = CrossPlatformPath(Path.GetFullPath(pathToVcpkg));
        var t_manifestPath = CrossPlatformPath(Path.GetFullPath(manifestPath));

        var spdxFile = @"{
    ""SPDXID"": ""SPDXRef - DOCUMENT"",
    ""documentNamespace"":
        ""https://spdx.org/spdxdocs/nlohmann-json-x64-linux-3.10.4-78c7f190-b402-44d1-a364-b9ac86392b84"",
    ""name"": ""nlohmann-json:x64-linux@3.10.4 69dcfc6886529ad2d210f71f132d743672a7e65d2c39f53456f17fc5fc08b278"",
    ""packages"": [
        {
            ""name"": ""nlohmann-json"",
            ""SPDXID"": ""SPDXRef-port"",
            ""versionInfo"": ""3.10.4#5"",
            ""downloadLocation"": ""git+https://github.com/Microsoft/vcpkg#ports/nlohmann-json"",
            ""homepage"": ""https://github.com/nlohmann/json"",
            ""licenseConcluded"": ""NOASSERTION"",
            ""licenseDeclared"": ""NOASSERTION"",
            ""copyrightText"": ""NOASSERTION"",
            ""description"": ""JSON for Modern C++"",
            ""comment"": ""This is the port (recipe) consumed by vcpkg.""
        }
    ]
}";
        var manifestFile = $@"{{
    ""manifest-path"": ""{t_pathToVcpkg.Replace("\\", "\\\\")}""
}}";

        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile(CrossPlatformPath(Path.GetFullPath("vcpkg_installed\\packageLocation\\vcpkg.spdx.json")), spdxFile)
            .WithFile(t_manifestPath, manifestFile)
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);

        var detectedComponents = componentRecorder.GetDependencyGraphsByLocation();

        var singleFileComponent = detectedComponents.FirstOrDefault();
        singleFileComponent.Should().NotBeNull();

        var expectedResult = singleFileComponent.Key.Replace("/tmp/", string.Empty);
        expectedResult.Should().Be(t_pathToVcpkg);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task TestVcpkgManifestAttributionForInstalledLayoutsAsync(bool nestedInstallRoot, bool fallbackManifest)
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), "vcpkg-manifest-tests");
        var installedRoot = Path.Combine(projectRoot, "vcpkg_installed");
        if (nestedInstallRoot)
        {
            installedRoot = Path.Combine(installedRoot, "x64-windows");
        }

        var spdxPath = Path.Combine(installedRoot, "x64-windows", "share", "test-port", "vcpkg.spdx.json");
        var manifestInfoPath = fallbackManifest
            ? Path.Combine(installedRoot, "manifest-info.json")
            : Path.Combine(installedRoot, "vcpkg", "manifest-info.json");
        var sourceManifest = Path.Combine(projectRoot, "vcpkg.json");

        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile("vcpkg.spdx.json", ManifestAttributionSbom, fileLocation: spdxPath)
            .WithFile("manifest-info.json", CreateManifestInfo(sourceManifest), fileLocation: manifestInfoPath)
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);
        var component = componentRecorder.GetDetectedComponents().Should().ContainSingle().Subject;
        var graphs = componentRecorder.GetDependencyGraphsByLocation();
        graphs.Keys.Should().ContainSingle().Which.Should().Be(sourceManifest);
        graphs[sourceManifest].Contains(component.Component.Id).Should().BeTrue();
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task TestVcpkgManifestAttributionPrefersNearestValidManifestAsync(bool validPreferredManifest)
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), "vcpkg-manifest-tests");
        var outerRoot = Path.Combine(projectRoot, "vcpkg_installed");
        var installedRoot = Path.Combine(outerRoot, "x64-windows");
        var spdxPath = Path.Combine(installedRoot, "x64-windows", "share", "test-port", "vcpkg.spdx.json");
        var preferredManifest = Path.Combine(projectRoot, "preferred", "vcpkg.json");
        var fallbackManifest = Path.Combine(projectRoot, "fallback", "vcpkg.json");
        var outerManifest = Path.Combine(projectRoot, "outer", "vcpkg.json");

        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile("vcpkg.spdx.json", ManifestAttributionSbom, fileLocation: spdxPath)
            .WithFile("manifest-info.json", validPreferredManifest ? CreateManifestInfo(preferredManifest) : "{}", fileLocation: Path.Combine(installedRoot, "vcpkg", "manifest-info.json"))
            .WithFile("manifest-info.json", CreateManifestInfo(fallbackManifest), fileLocation: Path.Combine(installedRoot, "manifest-info.json"))
            .WithFile("manifest-info.json", CreateManifestInfo(outerManifest), fileLocation: Path.Combine(outerRoot, "vcpkg", "manifest-info.json"))
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);
        componentRecorder.GetDetectedComponents().Should().ContainSingle();
        componentRecorder.GetDependencyGraphsByLocation().Keys.Should().ContainSingle()
            .Which.Should().Be(validPreferredManifest ? preferredManifest : fallbackManifest);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task TestVcpkgManifestAttributionDoesNotUseSiblingInstallRootAsync(bool hasMatchingManifest)
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), "vcpkg-manifest-tests");
        var outerRoot = Path.Combine(projectRoot, "vcpkg_installed");
        var installedRoot = Path.Combine(outerRoot, "x64-windows");
        var spdxPath = Path.Combine(installedRoot, "x64-windows", "share", "test-port", "vcpkg.spdx.json");
        var sourceManifest = Path.Combine(projectRoot, "vcpkg.json");

        this.detectorTestUtility
            .WithFile("vcpkg.spdx.json", ManifestAttributionSbom, fileLocation: spdxPath)
            .WithFile("manifest-info.json", CreateManifestInfo(Path.Combine(projectRoot, "other", "vcpkg.json")), fileLocation: Path.Combine(outerRoot, "x86-windows", "vcpkg", "manifest-info.json"));

        if (hasMatchingManifest)
        {
            this.detectorTestUtility.WithFile("manifest-info.json", CreateManifestInfo(sourceManifest), fileLocation: Path.Combine(installedRoot, "vcpkg", "manifest-info.json"));
        }

        var (scanResult, componentRecorder) = await this.detectorTestUtility.ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);
        componentRecorder.GetDetectedComponents().Should().ContainSingle();
        componentRecorder.GetDependencyGraphsByLocation().Keys.Should().ContainSingle()
            .Which.Should().Be(hasMatchingManifest ? sourceManifest : spdxPath);
    }

    [TestMethod]
    public async Task TestVcpkgManifestAttributionRequiresInstalledDirectoryAsync()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), "vcpkg-manifest-tests");
        var installedRoot = Path.Combine(projectRoot, "vcpkg_installed_backup");
        var spdxPath = Path.Combine(installedRoot, "x64-windows", "share", "test-port", "vcpkg.spdx.json");

        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile("vcpkg.spdx.json", ManifestAttributionSbom, fileLocation: spdxPath)
            .WithFile("manifest-info.json", CreateManifestInfo(Path.Combine(projectRoot, "vcpkg.json")), fileLocation: Path.Combine(installedRoot, "vcpkg", "manifest-info.json"))
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);
        componentRecorder.GetDependencyGraphsByLocation().Keys.Should().ContainSingle().Which.Should().Be(spdxPath);
    }

    [TestMethod]
    public async Task TestVcpkgManifestAttributionDoesNotCrossInstalledTreeAsync()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), "vcpkg-manifest-tests");
        var outerRoot = Path.Combine(projectRoot, "vcpkg_installed");
        var installedRoot = Path.Combine(outerRoot, "nested-project", "vcpkg_installed");
        var spdxPath = Path.Combine(installedRoot, "x64-windows", "share", "test-port", "vcpkg.spdx.json");

        var (scanResult, componentRecorder) = await this.detectorTestUtility
            .WithFile("vcpkg.spdx.json", ManifestAttributionSbom, fileLocation: spdxPath)
            .WithFile("manifest-info.json", CreateManifestInfo(Path.Combine(projectRoot, "vcpkg.json")), fileLocation: Path.Combine(outerRoot, "vcpkg", "manifest-info.json"))
            .ExecuteDetectorAsync();

        scanResult.ResultCode.Should().Be(ProcessingResultCode.Success);
        componentRecorder.GetDependencyGraphsByLocation().Keys.Should().ContainSingle().Which.Should().Be(spdxPath);
    }

    private static string CreateManifestInfo(string manifestPath) => JsonSerializer.Serialize(new Dictionary<string, string> { ["manifest-path"] = manifestPath });

    private static string CrossPlatformPath(string relPath)
    {
        var segments = relPath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        return Path.Combine(segments);
    }
}
