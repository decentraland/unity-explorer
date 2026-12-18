using DCL.McpServer.Core;
using DCL.McpServer.Tools;
using DCL.Nametags;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using System.Threading;
using UnityEngine;

namespace DCL.McpServer.Tests
{
    public class SetNametagsToolShould
    {
        private NametagsData data = null!;
        private SetNametagsTool tool = null!;

        [SetUp]
        public void Setup()
        {
            data = ScriptableObject.CreateInstance<NametagsData>();
            data.showNameTags = true;
            tool = new SetNametagsTool(data);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(data);
        }

        [Test]
        public void HideTheNametags()
        {
            McpToolResult result = Execute(new JObject { ["visible"] = false });

            Assert.That(data.showNameTags, Is.False);
            Assert.That(result.Payload["isError"]?.Value<bool>() ?? false, Is.False);
            Assert.That(JObject.Parse(PayloadText(result))["previousVisible"]?.Value<bool>(), Is.True);
        }

        [Test]
        public void ShowTheNametags()
        {
            data.showNameTags = false;

            Execute(new JObject { ["visible"] = true });

            Assert.That(data.showNameTags, Is.True);
        }

        [Test]
        public void BeIdempotent()
        {
            Execute(new JObject { ["visible"] = false });
            Execute(new JObject { ["visible"] = false });

            Assert.That(data.showNameTags, Is.False);
        }

        [Test]
        public void RefuseAMissingOrNonBooleanArgument()
        {
            McpToolResult missing = Execute(new JObject());
            McpToolResult wrongType = Execute(new JObject { ["visible"] = "yes" });

            Assert.That(missing.Payload["isError"]?.Value<bool>(), Is.True);
            Assert.That(wrongType.Payload["isError"]?.Value<bool>(), Is.True);
            Assert.That(data.showNameTags, Is.True);
        }

        private McpToolResult Execute(JObject arguments) =>
            tool.ExecuteAsync(arguments, CancellationToken.None).GetAwaiter().GetResult();

        private static string PayloadText(McpToolResult result) =>
            result.Payload["content"]?[0]?["text"]?.Value<string>() ?? string.Empty;
    }
}
