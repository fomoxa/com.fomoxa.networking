#if UNITY_7000_0_OR_NEWER
using System;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Fomoxa.Unity.Editor;
using NUnit.Framework;

namespace Fomoxa.Unity.Tests
{
    public sealed class FomoxaLinkXmlBuildTest
    {
        [Test]
        public void EveryKeptMethodExistsInTheClassLibrary()
        {
            XDocument link = XDocument.Load(new FomoxaLinkXmlBuild().GenerateAdditionalLinkXmlFile(null, null));
            XElement[] methods = link.Descendants("method").ToArray();

            Assert.IsNotEmpty(methods);
            foreach (XElement method in methods)
            {
                XElement type = method.Parent;
                string assembly = type.Parent.Attribute("fullname").Value;
                Type kept = Type.GetType($"{type.Attribute("fullname").Value}, {assembly}", true);
                string name = method.Attribute("name").Value;

                Assert.AreEqual(assembly, kept.Assembly.GetName().Name);
                Assert.IsTrue(kept.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Any(declared => declared.Name == name), name);
            }
        }
    }
}
#endif
