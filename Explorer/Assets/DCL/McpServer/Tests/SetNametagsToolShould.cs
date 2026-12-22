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
            // Act
            McpToolResult result = Execute(new JObject { ["visible"] = false });

            // Assert
            Assert.That(data.showNameTags, Is.False);
            Assert.That(result.Payload["isError"], Is.Null);
            Assert.That(JObject.Parse(PayloadText(result))["previousVisible"]?.Value<bool>(), Is.True);
        }

        [Test]
        public void ShowTheNametags()
        {
            // Arrange
            data.showNameTags = false;

            // Act
            Execute(new JObject { ["visible"] = true });

            // Assert
            Assert.That(data.showNameTags, Is.True);
        }

        [Test]
        public void BeIdempotent()
        {
            // Arrange
            Execute(new JObject { ["visible"] = false });

            // Act
            McpToolResult second = Execute(new JObject { ["visible"] = false });

            // Assert
            Assert.That(data.showNameTags, Is.False);
            Assert.That(second.Payload["isError"], Is.Null);
            Assert.That(JObject.Parse(PayloadText(second))["previousVisible"]?.Value<bool>(), Is.False);
        }

        [TestCase("{}")]
        [TestCase("{\"visible\":null}")]
        [TestCase("{\"visible\":\"yes\"}")]
        public void RefuseAMissingOrNonBooleanVisible(string arguments)
        {
            // Act
            McpToolResult result = Execute(JObject.Parse(arguments));

            // Assert
            Assert.That(result.Payload["isError"]?.Value<bool>(), Is.True);
            Assert.That(data.showNameTags, Is.True);
        }

        private McpToolResult Execute(JObject arguments) =>
            tool.ExecuteAsync(arguments, CancellationToken.None).GetAwaiter().GetResult();

        private static string PayloadText(McpToolResult result) =>
            result.Payload["content"]?[0]?["text"]?.Value<string>() ?? string.Empty;
    }
}
