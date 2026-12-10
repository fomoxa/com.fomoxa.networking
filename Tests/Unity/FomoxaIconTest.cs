using Fomoxa.Networking;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class FomoxaIconTest
    {
        private const string IconFolder = "Packages/com.fomoxa.networking/Editor/Icons/";

        [Test]
        public void EveryPublicComponentAndAssetTypeOfThePackagesCarriesTheFomoxaIcon()
        {
            List<Type> types = new[] { "Fomoxa.Unity", "Fomoxa.Unity.Steam" }
                .Select(name => AppDomain.CurrentDomain.GetAssemblies().Single(assembly => assembly.GetName().Name == name))
                .SelectMany(assembly => assembly.GetExportedTypes())
                .Where(type => typeof(MonoBehaviour).IsAssignableFrom(type) || typeof(ScriptableObject).IsAssignableFrom(type))
                .ToList();

            CollectionAssert.IsSupersetOf(types.Select(type => type.Name), new[] { "NetworkObject", "NetworkBehaviour", "NetworkTransport", "NetworkAuthenticator", "ObserverRule", "NetworkPhysics", "NetworkPrefabList", "SteamNetworkTransport" });
            foreach (Type type in types)
            {
                Assert.AreEqual(FomoxaIcon.Path, type.GetCustomAttribute<IconAttribute>(false)?.path, type.FullName);
            }
        }

        [Test]
        public void TheIconsAreGuiTexturesWithoutMipmapsOrCompressionInBothSizesAndBothSkins()
        {
            foreach ((string name, int size) in new[] { ("FomoxaIcon.png", 64), ("FomoxaIcon@2x.png", 128), ("d_FomoxaIcon.png", 64), ("d_FomoxaIcon@2x.png", 128) })
            {
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(IconFolder + name);
                Assert.IsNotNull(texture, name);
                Assert.AreEqual(size, texture.width, name);
                Assert.AreEqual(size, texture.height, name);
                var importer = (TextureImporter)AssetImporter.GetAtPath(IconFolder + name);
                Assert.AreEqual(TextureImporterType.GUI, importer.textureType, name);
                Assert.IsFalse(importer.mipmapEnabled, name);
                Assert.IsTrue(importer.alphaIsTransparency, name);
                Assert.AreEqual(TextureImporterCompression.Uncompressed, importer.textureCompression, name);
            }

            Assert.AreEqual(IconFolder + "FomoxaIcon.png", FomoxaIcon.Path);
        }

        [Test]
        public void ThePackageTypesAndAnApplicationSubclassShowTheIconOfTheCurrentSkin()
        {
            string expected = EditorGUIUtility.isProSkin ? "d_FomoxaIcon" : "FomoxaIcon";
            foreach (Type type in new[] { typeof(NetworkObject), typeof(NetworkTransform), typeof(RecordingBehaviour) })
            {
                Assert.AreEqual(expected, AssetPreview.GetMiniTypeThumbnail(type)?.name, type.Name);
            }

            Assert.IsNull(typeof(RecordingBehaviour).GetCustomAttribute<IconAttribute>(false));
        }
    }
}
