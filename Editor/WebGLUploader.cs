using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Elympics.Core.Logger;
using UnityEngine;

namespace Elympics.Editor
{
    internal class ElympicsUploadInputException : ElympicsException
    {
        public ElympicsUploadInputException(string message)
            : base(message)
        { }
    }

    internal static class WebGLUploader
    {
        private const string NamePattern = "^[0-9-a-zA-Z.]+$";
        private const int MaxStreamingAssetsVersionLength = 63;
        private const string AddressablesDirectoryName = "aa";
        private const string AddressablesSettingsFileName = "settings.json";
        private const string CatalogFileNamePrefix = "catalog";

        /// <summary>Generated in memory and uploaded to bucket so client doesn't have to list it to discover variants.</summary>
        /// <remarks>Only used in <see cref="StreamingAssetsLayout.AddressableVariants" />.</remarks>
        private const string VariantsManifestFileName = "variants.meta.json";

        [Serializable]
        internal class VariantsManifest
        {
            public string[] variants;
        }

        private static void ValidateVersionCharacters(string label, string version)
        {
            if (!Regex.IsMatch(version, NamePattern))
                throw new ElympicsUploadInputException($"{label} '{version}' contains invalid characters. Only alphanumeric characters, \"-\" and \".\" are allowed.");
        }

        internal static void PrepareStreamingAssetsFiles(
            string rootPath,
            string version,
            StreamingAssetsLayout layout,
            out List<string> relativePaths,
            out Dictionary<string, byte[]> generatedFiles)
        {
            generatedFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
                throw new ElympicsUploadInputException($"Content directory '{rootPath}' does not exist.");

            if (string.IsNullOrEmpty(version))
                throw new ElympicsUploadInputException("Content version cannot be empty.");

            ValidateVersionCharacters("Content version", version);

            if (version.Length > MaxStreamingAssetsVersionLength)
                throw new ElympicsUploadInputException($"Content version '{version}' is too long - {version.Length} characters, maximum is {MaxStreamingAssetsVersionLength}.");

            var root = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            List<string> files;
            List<string> variantNames = null;
            switch (layout)
            {
                case StreamingAssetsLayout.AddressableVariants:
                    CollectAddressableVariants(root, out files, out variantNames);
                    break;
                case StreamingAssetsLayout.UnstructuredAssets:
                    files = CollectFilesRecursively(root, root);
                    break;
                default:
                    throw new ElympicsUploadInputException($"Unknown content layout '{layout}'.");
            }

            if (files.Count == 0)
                throw new ElympicsUploadInputException($"No files found in '{rootPath}'.");

            files.Sort(StringComparer.OrdinalIgnoreCase);

            if (variantNames != null)
            {
                generatedFiles[VariantsManifestFileName] = CreateVariantsManifest(variantNames);
                files.Add(VariantsManifestFileName);
            }

            relativePaths = files;
        }

        private static byte[] CreateVariantsManifest(List<string> variantNames)
        {
            var manifest = new VariantsManifest { variants = variantNames.OrderBy(name => name, StringComparer.Ordinal).ToArray() };
            return Encoding.UTF8.GetBytes(JsonUtility.ToJson(manifest));
        }

        /// <exception cref="ElympicsUploadInputException">
        /// The directory is not a set of Addressables variant builds. The message lists every problem found, not just the first.
        /// </exception>
        private static void CollectAddressableVariants(string root, out List<string> relativePaths, out List<string> variantNames)
        {
            var errors = new List<string>();

            var looseFiles = Directory.GetFiles(root).Select(Path.GetFileName).ToList();
            if (looseFiles.Count > 0)
                ElympicsLogger.LogWarning($"Uploading {looseFiles.Count} file(s) found directly in '{root}', outside any variant: {string.Join(", ", looseFiles)}.");

            var variantDirectories = Directory.GetDirectories(root);
            if (variantDirectories.Length == 0)
                throw new ElympicsUploadInputException(
                    $"Content directory '{root}' contains no variant directories. The {nameof(StreamingAssetsLayout.AddressableVariants)} layout expects one directory per variant, "
                    + $"each containing its own \"{AddressablesDirectoryName}\" directory. Use {nameof(StreamingAssetsLayout.UnstructuredAssets)} to upload a path as-is.");

            var misplacedDirectories = Directory.GetDirectories(root, AddressablesDirectoryName, SearchOption.AllDirectories)
                .Select(directory => ToRelativePath(root, directory))
                .Where(directory => directory.Count(character => character == '/') != 1)
                .ToList();
            if (misplacedDirectories.Count > 0)
                errors.Add($"Unexpected \"{AddressablesDirectoryName}\" directories at the wrong depth: {string.Join(", ", misplacedDirectories)}. "
                    + $"The {nameof(StreamingAssetsLayout.AddressableVariants)} layout requires exactly one per variant, at \"{{variant}}/{AddressablesDirectoryName}\".");

            var files = new List<string>(looseFiles);
            var names = new List<string>();
            var variantsByCatalogFormat = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var variantDirectory in variantDirectories)
            {
                var variantName = Path.GetFileName(variantDirectory);
                names.Add(variantName);
                files.AddRange(CollectFilesRecursively(root, variantDirectory));

                var addressablesDirectory = Path.Combine(variantDirectory, AddressablesDirectoryName);
                if (!Directory.Exists(addressablesDirectory))
                {
                    errors.Add($"Variant directory '{variantName}' does not contain an \"{AddressablesDirectoryName}\" directory, so it is not an Addressables content build. "
                        + $"The {nameof(StreamingAssetsLayout.AddressableVariants)} layout requires '{variantName}/{AddressablesDirectoryName}/...'.");
                    continue;
                }

                var addressablesFileNames = Directory.GetFiles(addressablesDirectory).Select(Path.GetFileName).ToList();
                var catalogFormats = new[] { ".json", ".bin" }.Where(format => addressablesFileNames.Contains(CatalogFileNamePrefix + format, StringComparer.OrdinalIgnoreCase)).ToList();

                if (catalogFormats.Count == 0)
                    errors.Add($"Variant '{variantName}' has no catalog - '{variantName}/{AddressablesDirectoryName}' contains neither \"{CatalogFileNamePrefix}.json\" nor \"{CatalogFileNamePrefix}.bin\".");
                if (!addressablesFileNames.Contains(AddressablesSettingsFileName, StringComparer.OrdinalIgnoreCase))
                    errors.Add($"Variant '{variantName}' is missing '{variantName}/{AddressablesDirectoryName}/{AddressablesSettingsFileName}'.");

                foreach (var catalogFormat in catalogFormats)
                {
                    if (!variantsByCatalogFormat.TryGetValue(catalogFormat, out var formatVariants))
                        variantsByCatalogFormat[catalogFormat] = formatVariants = new List<string>();
                    formatVariants.Add(variantName);
                }
            }

            if (variantsByCatalogFormat.Count > 1)
                ElympicsLogger.LogWarning($"Variants use mixed catalog formats: {string.Join("; ", variantsByCatalogFormat.Select(entry => $"{CatalogFileNamePrefix}{entry.Key} - {string.Join(", ", entry.Value)}"))}. "
                    + "This is usually an ENABLE_JSON_CATALOG mismatch between content builds; the client can only load the format it was built for.");

            if (errors.Count > 0)
                throw new ElympicsUploadInputException(string.Join(Environment.NewLine, errors));

            relativePaths = files;
            variantNames = names;
        }

        private static List<string> CollectFilesRecursively(string root, string directory) =>
            Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Select(filePath => ToRelativePath(root, filePath)).ToList();

        private static string ToRelativePath(string root, string fullPath) =>
            fullPath[root.Length..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
    }
}
