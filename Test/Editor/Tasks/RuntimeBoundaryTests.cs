using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor.Compilation;

namespace GDGeek.Tests
{
    public sealed class RuntimeBoundaryTests
    {
        [TestCase(AssembliesType.Editor)]
        [TestCase(AssembliesType.Player)]
        public void SchedulingCanCompileWithoutOptionalImplementations(AssembliesType target)
        {
            var assemblies = CompilationPipeline.GetAssemblies(target).ToDictionary(a => a.name);
            var runtime = assemblies["GDGeek.Runtime"];
            foreach (string feature in new[] { "GDGeek.Downloads", "GDGeek.Voxel" })
            {
                Assert.That(assemblies.ContainsKey(feature), Is.True, feature);
                var module = assemblies[feature];
                Assert.That(module.assemblyReferences.Select(a => a.name), Does.Contain(runtime.name));
                Assert.That(runtime.assemblyReferences.Select(a => a.name), Does.Not.Contain(feature));
                Assert.IsFalse(module.sourceFiles.Any(f => f.EndsWith("VoxelGeekImoprter.cs")));
            }
            Assert.IsFalse(runtime.sourceFiles.Any(f =>
                f.Replace('\\', '/').Contains("/Plugins/Voxel/") ||
                f.Replace('\\', '/').Contains("/Plugins/GDGeek/FileDownload/")));
        }

        [TestCase("GDGeek.Task", "GDGeek.Runtime")]
        [TestCase("GDGeek.FSM", "GDGeek.Runtime")]
        [TestCase("GDGeek.FileDownload.FileData", "GDGeek.Runtime")]
        [TestCase("GDGeek.FileDownload.FileManager", "GDGeek.Downloads")]
        [TestCase("GDGeek.VoxelBuilder", "GDGeek.Voxel")]
        public void RuntimeTypesHaveOneOwner(string typeName, string assemblyName)
        {
            var types = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(typeName, false)).Where(t => t != null).Distinct().ToArray();
            Assert.That(types, Has.Length.EqualTo(1), typeName);
            Assert.AreEqual(assemblyName, types[0].Assembly.GetName().Name);
        }
    }
}
