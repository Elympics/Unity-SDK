#nullable enable

using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace Elympics.Editor.Tests
{
    [Category("StreamingAssets")]
    public class TestPrepareStreamingAssetsFiles
    {
        private TempDirectory _temp = null!;

        [SetUp]
        public void SetUp() => _temp = new TempDirectory("ElympicsTestStreamingAssets");

        [TearDown]
        public void TearDown() => _temp.Dispose();

        [Test]
        public void AddressableVariants_ListsEveryVariantFileAndAddsTheVariantsManifest()
        {
            CreateVariant("low", "catalog.json");
            CreateVariant("high", "catalog.json");

            WebGLUploader.PrepareStreamingAssetsFiles(_temp.Path, "v1.0", StreamingAssetsLayout.AddressableVariants, out var paths, out var generated);

            Assert.That(paths, Is.EqualTo(new[]
            {
                "high/aa/bundle.bundle",
                "high/aa/catalog.json",
                "high/aa/settings.json",
                "low/aa/bundle.bundle",
                "low/aa/catalog.json",
                "low/aa/settings.json",
                "variants.meta.json",
            }));
            Assert.That(generated.Keys, Is.EquivalentTo(new[] { "variants.meta.json" }));
            var manifest = JsonUtility.FromJson<WebGLUploader.VariantsManifest>(Encoding.UTF8.GetString(generated["variants.meta.json"]));
            Assert.That(manifest.variants, Is.EqualTo(new[] { "high", "low" }));
        }

        [Test]
        public void AddressableVariants_AcceptsABinaryCatalog()
        {
            CreateVariant("default", "catalog.bin");

            WebGLUploader.PrepareStreamingAssetsFiles(_temp.Path, "v1", StreamingAssetsLayout.AddressableVariants, out var paths, out _);

            Assert.That(paths, Does.Contain("default/aa/catalog.bin"));
        }

        [Test]
        public void AddressableVariants_ReportsEveryBrokenVariant()
        {
            _ = Directory.CreateDirectory(Path.Combine(_temp.Path, "noAa"));
            CreateFile("noCatalog/aa/settings.json");
            CreateFile("noSettings/aa/catalog.json");

            var exception = Assert.Throws<ElympicsUploadInputException>(() =>
                WebGLUploader.PrepareStreamingAssetsFiles(_temp.Path, "v1", StreamingAssetsLayout.AddressableVariants, out _, out _));

            Assert.That(exception.Message, Does.Contain("'noAa'").And.Contain("'noCatalog' has no catalog").And.Contain("'noSettings' is missing"));
        }

        [Test]
        public void AddressableVariants_RejectsAFolderWithoutVariants()
        {
            CreateFile("loose.txt");

            _ = Assert.Throws<ElympicsUploadInputException>(() =>
                WebGLUploader.PrepareStreamingAssetsFiles(_temp.Path, "v1", StreamingAssetsLayout.AddressableVariants, out _, out _));
        }

        [Test]
        public void UnstructuredAssets_ListsAllFilesWithoutAManifest()
        {
            CreateFile("b.txt");
            CreateFile("sub/a.txt");

            WebGLUploader.PrepareStreamingAssetsFiles(_temp.Path, "v1", StreamingAssetsLayout.UnstructuredAssets, out var paths, out var generated);

            Assert.That(paths, Is.EqualTo(new[] { "b.txt", "sub/a.txt" }));
            Assert.That(generated, Is.Empty);
        }

        [TestCase("")]
        [TestCase("v 1")]
        [TestCase("v/1")]
        public void RejectsAnInvalidVersion(string version)
        {
            CreateFile("a.txt");

            _ = Assert.Throws<ElympicsUploadInputException>(() =>
                WebGLUploader.PrepareStreamingAssetsFiles(_temp.Path, version, StreamingAssetsLayout.UnstructuredAssets, out _, out _));
        }

        [Test]
        public void RejectsATooLongVersion()
        {
            CreateFile("a.txt");

            _ = Assert.Throws<ElympicsUploadInputException>(() =>
                WebGLUploader.PrepareStreamingAssetsFiles(_temp.Path, new string('v', 64), StreamingAssetsLayout.UnstructuredAssets, out _, out _));
        }

        private void CreateVariant(string name, string catalogFileName)
        {
            foreach (var file in new List<string> { catalogFileName, "settings.json", "bundle.bundle" })
                CreateFile($"{name}/aa/{file}");
        }

        private void CreateFile(string relativePath)
        {
            var path = Path.Combine(_temp.Path, relativePath);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, relativePath);
        }
    }
}
