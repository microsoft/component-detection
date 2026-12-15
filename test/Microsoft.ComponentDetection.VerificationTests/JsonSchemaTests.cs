#nullable disable
namespace Microsoft.ComponentDetection.VerificationTests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.ComponentDetection.Contracts.BcdeModels;
using Microsoft.ComponentDetection.Contracts.TypedComponent;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Schema;
using Newtonsoft.Json.Schema.Generation;
using Newtonsoft.Json.Serialization;
using SystemTextJson = System.Text.Json.Serialization;

[TestClass]
public class JsonSchemaTests
{
    private string manifestFile;
    private string repoManifestSchemaJson;
    private JSchema repoManifestSchema;
    private DirectoryInfo artifactsDir;

    [TestInitialize]
    public async Task InitializeAsync()
    {
        var docsDir = new DirectoryInfo(Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE"), "docs", "schema"));

        this.artifactsDir = new DirectoryInfo(Environment.GetEnvironmentVariable("GITHUB_NEW_ARTIFACTS_DIR"));
        this.manifestFile = await ReadFileAsync(this.artifactsDir, "ScanManifest*.json");
        this.repoManifestSchemaJson = await ReadFileAsync(docsDir, "manifest.schema.json");
        this.repoManifestSchema = JSchema.Parse(this.repoManifestSchemaJson);
    }

    private static async Task<string> ReadFileAsync(DirectoryInfo dir, string pattern)
    {
        var files = dir.GetFiles(pattern);
        files.Should().HaveCountGreaterThan(0, $"There should be at least one file matching the pattern {pattern}");
        return await File.ReadAllTextAsync(files.First().FullName);
    }

    [TestMethod]
    public void CheckJsonSchemaUpdated()
    {
        var currentSchema = CreateCurrentSchema();

        // Write schema to output dir
        var schemaFile = Path.Combine(this.artifactsDir.FullName, "manifest.schema.json");
        File.WriteAllText(schemaFile, currentSchema.ToString());

        // JSchema converts implicitly to an empty JToken, so compare the serialized schemas instead.
        JToken.DeepEquals(JToken.Parse(this.repoManifestSchemaJson), JToken.Parse(currentSchema.ToString())).Should().BeTrue($"The schema in docs should be updated to match the current schema.");
    }

    [TestMethod]
    public void VerifyManifestConformsJsonSchema()
    {
        var manifest = JObject.Parse(this.manifestFile);
        var valid = manifest.IsValid(this.repoManifestSchema, out IList<string> errors);

        valid.Should().BeTrue($"The manifest generated from CD should conform to the JSON Schema in `docs/schema`. Errors: {string.Join(Environment.NewLine, errors)}");
    }

    private static JSchema CreateCurrentSchema()
    {
        var generator = new JSchemaGenerator
        {
            ContractResolver = new SystemTextJsonContractResolver(),
        };
        generator.GenerationProviders.Add(new StringEnumGenerationProvider());

        var schema = generator.Generate(typeof(ScanResult));
        schema.ExtensionData.Add("$schema", "http://json-schema.org/draft-07/schema#");

        return schema;
    }

    /// <summary>
    /// Applies the System.Text.Json attributes on the contract models, so the generated schema
    /// describes the manifest that the scanner writes.
    /// </summary>
    private sealed class SystemTextJsonContractResolver : DefaultContractResolver
    {
        protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
        {
            var property = base.CreateProperty(member, memberSerialization);

            // TypedComponentSystemTextJsonConverter writes the "type" discriminator itself,
            // so System.Text.Json ignores this property but the manifest still contains it.
            if (member.DeclaringType == typeof(TypedComponent) && member.Name == nameof(TypedComponent.Type))
            {
                property.PropertyName = "type";
                return property;
            }

            var propertyName = member.GetCustomAttribute<SystemTextJson.JsonPropertyNameAttribute>();
            if (propertyName != null)
            {
                property.PropertyName = propertyName.Name;
            }

            var ignore = member.GetCustomAttribute<SystemTextJson.JsonIgnoreAttribute>();
            if (ignore?.Condition == SystemTextJson.JsonIgnoreCondition.Always)
            {
                property.Ignored = true;
            }
            else if (ignore?.Condition == SystemTextJson.JsonIgnoreCondition.WhenWritingNull)
            {
                property.NullValueHandling = NullValueHandling.Ignore;
            }

            return property;
        }
    }
}
