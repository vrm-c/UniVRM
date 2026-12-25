using System;
using System.Reflection;
using NUnit.Framework;
using UniGLTF.SpringBoneJobs;
using UniGLTF.SpringBoneJobs.InputPorts;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace UniGLTF
{
    public class FastSpringBoneBufferTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("Spring bone tests");

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_root);

        private FastSpringBoneBuffer MakeBuffer()
        {
            var model = new GameObject("model").transform;
            model.SetParent(_root.transform, false);
            var head = new GameObject("head").transform;
            head.SetParent(model, false);
            var tail = new GameObject("tail").transform;
            tail.SetParent(head, false);
            tail.localPosition = Vector3.up;
            return new FastSpringBoneBuffer(model, new[]
            {
                new FastSpringBoneSpring
                {
                    joints = new[]
                    {
                        new FastSpringBoneJoint { Transform = head, DefaultLocalRotation = Quaternion.identity },
                        new FastSpringBoneJoint { Transform = tail, DefaultLocalRotation = Quaternion.identity },
                    },
                    colliders = Array.Empty<FastSpringBoneCollider>(),
                },
            });
        }

        [Test]
        public void DisposedBufferDoesNotAllocateTailBackups()
        {
            var buffer = MakeBuffer();
            buffer.Dispose();
            using var tails = new NativeArray<float3>(1, Allocator.Temp);
            buffer.BackupCurrentTails(tails, tails, 0);

            AssertNoBackups(buffer);
            Assert.DoesNotThrow(buffer.Dispose);
        }

        private static void AssertNoBackups(FastSpringBoneBuffer buffer)
        {
            // Check the two allocations specifically, without relying on global leak detection
            // or waiting for a domain reload. Release either one if the regression returns.
            var allocated = 0;
            foreach (var fieldName in new[] { "_currentTailsBackup", "_nextTailsBackup" })
            {
                var field = typeof(FastSpringBoneBuffer).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
                var backup = (NativeArray<float3>)field.GetValue(buffer);
                if (backup.IsCreated)
                {
                    backup.Dispose();
                    ++allocated;
                }
            }
            Assert.AreEqual(0, allocated, "Tail backups were allocated after Dispose");
        }

        [Test]
        public void ReplacingThenRemovingFirstBufferPreservesSecondBuffersTails()
        {
            using var second = MakeBuffer();
            using var combiner = new FastSpringBoneBufferCombiner();
            var first = MakeBuffer();
            try
            {
                combiner.Register(first, null);
                combiner.Register(second, null);
                combiner.ReconstructIfDirty(default).Complete();

                var current = new float3(1, 2, 3);
                var next = new float3(4, 5, 6);
                var currentTails = combiner.Combined.CurrentTails;
                var nextTails = combiner.Combined.NextTails;
                currentTails[1] = current;
                nextTails[1] = next;

                for (var i = 0; i < 2; ++i)
                {
                    var old = first;
                    first = MakeBuffer();
                    old.Dispose();
                    combiner.Register(first, old);
                    combiner.ReconstructIfDirty(default).Complete();
                    AssertNoBackups(old);
                    Assert.AreEqual(current, combiner.Combined.CurrentTails[1]);
                    Assert.AreEqual(next, combiner.Combined.NextTails[1]);
                }

                var removed = first;
                removed.Dispose();
                combiner.Register(null, removed);
                first = null;
                combiner.ReconstructIfDirty(default).Complete();
                AssertNoBackups(removed);
                Assert.AreEqual(1, combiner.Combined.Logics.Length);
                Assert.AreEqual(current, combiner.Combined.CurrentTails[0]);
                Assert.AreEqual(next, combiner.Combined.NextTails[0]);
            }
            finally
            {
                first?.Dispose();
            }
        }
    }
}
