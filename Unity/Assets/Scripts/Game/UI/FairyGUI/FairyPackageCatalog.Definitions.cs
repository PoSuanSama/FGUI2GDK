using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Game
{
    internal sealed partial class FairyPackageCatalog
    {
        internal sealed class PackageDefinition
        {
            internal readonly string Id;
            internal readonly string Name;
            internal readonly string DescriptorAsset;
            internal readonly string DescriptorSha256;
            internal readonly List<PackageDefinition> Dependencies = new List<PackageDefinition>();
            internal readonly Dictionary<string, RuntimeAssetDefinition> RuntimeAssetsByFileName =
                new Dictionary<string, RuntimeAssetDefinition>(StringComparer.Ordinal);

            internal PackageDefinition(
                string id,
                string name,
                string descriptorAsset,
                string descriptorSha256)
            {
                Id = id;
                Name = name;
                DescriptorAsset = descriptorAsset;
                DescriptorSha256 = descriptorSha256;
            }
        }

        internal sealed class RuntimeAssetDefinition
        {
            internal readonly string Path;
            internal readonly string Sha256;

            internal RuntimeAssetDefinition(string path, string sha256)
            {
                Path = path;
                Sha256 = sha256;
            }
        }

        private sealed class ManifestData
        {
            [JsonProperty("schemaVersion")]
            public int SchemaVersion;

            [JsonProperty("packages")]
            public PackageData[] Packages;
        }

        private sealed class PackageData
        {
            [JsonProperty("id")]
            public string Id;

            [JsonProperty("name")]
            public string Name;

            [JsonProperty("dependencies")]
            public string[] Dependencies;

            [JsonProperty("descriptorAsset")]
            public string DescriptorAsset;

            [JsonProperty("descriptorSha256")]
            public string DescriptorSha256;

            [JsonProperty("runtimeAssets")]
            public RuntimeAssetData[] RuntimeAssets;
        }

        private sealed class RuntimeAssetData
        {
            [JsonProperty("path")]
            public string Path;

            [JsonProperty("sha256")]
            public string Sha256;
        }
    }
}
