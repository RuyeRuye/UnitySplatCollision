using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor.PackageManager;

namespace SplatCollision.Tests
{
    public sealed class SplatLogicLayerTests
    {
        static string PackageRoot
        {
            get
            {
                var package = PackageInfo.FindForAssembly(typeof(SvoVoxelCollision).Assembly);
                Assert.That(package, Is.Not.Null);
                return package.resolvedPath;
            }
        }

        static string[] Sources(string directory)
        {
            var files = Directory.GetFiles(Path.Combine(PackageRoot, "Runtime", "Logic", directory), "*.cs", SearchOption.AllDirectories);
            Assert.That(files.Length, Is.GreaterThan(0), directory + " source directory must not disappear.");
            return files;
        }

        static string Code(string path) => Regex.Replace(File.ReadAllText(path),
            @"//[^\r\n]*|/\*[\s\S]*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])'", " ");

        static HashSet<string> DeclaredTypes(params string[] directories)
        {
            var names = new HashSet<string>();
            foreach (var directory in directories)
                foreach (var path in Sources(directory))
                    foreach (Match declaration in Regex.Matches(Code(path), @"\b(?:class|struct|interface|enum)\s+(\w+)"))
                        names.Add(declaration.Groups[1].Value);
            Assert.That(names.Count, Is.GreaterThan(0));
            return names;
        }

        static void RejectTypes(string directory, HashSet<string> forbidden)
        {
            foreach (var path in Sources(directory))
                foreach (Match token in Regex.Matches(Code(path), @"\b[A-Za-z_]\w*\b"))
                    Assert.That(forbidden.Contains(token.Value), Is.False,
                        Path.GetFileName(path) + " must not depend on higher-layer type " + token.Value);
        }

        [Test]
        public void LogicDirectoriesShareCoreAssemblyAndRuntimeHasOnlyTwoAssemblies()
        {
            var assembly = typeof(SvoVoxelCollision).Assembly;
            Assert.That(assembly.GetName().Name, Is.EqualTo("SplatCollision.Core"));
            Assert.That(typeof(SvoPlacementContext).Assembly, Is.SameAs(assembly));
            Assert.That(typeof(CollisionContext).Assembly, Is.SameAs(assembly));
            var runtime = Path.Combine(PackageRoot, "Runtime");
            Assert.That(File.Exists(Path.Combine(runtime, "Logic", "SplatCollision.Core.asmdef")), Is.True);
            var definitions = Directory.GetFiles(runtime, "*.asmdef", SearchOption.AllDirectories).Select(Path.GetFileName).ToArray();
            Assert.That(definitions, Is.EquivalentTo(new[] { "SplatCollision.Core.asmdef", "SplatCollision.Unity.asmdef" }));
        }

        [Test]
        public void CoreSourcesDoNotReferencePlacementOrCompositionTypes()
        {
            RejectTypes("Core", DeclaredTypes("Placement", "Composition"));
        }

        [Test]
        public void PlacementSourcesDoNotOwnProviderRegistrationOrCompositionLifecycle()
        {
            RejectTypes("Placement", DeclaredTypes("Composition"));
        }
    }
}
