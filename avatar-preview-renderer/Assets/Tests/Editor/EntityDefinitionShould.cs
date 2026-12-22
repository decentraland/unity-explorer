using Data;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Tests
{
    public class EntityDefinitionShould
    {
        [Test]
        public void KeepAWearableWithoutTheFlagOutlined()
        {
            // Act
            var definition = EntityDefinition.FromDefinitionJson(WearableJson(""));

            // Assert
            Assert.IsTrue(definition.OutlineCompatible);
        }

        [Test]
        public void LeaveAWearableThatOptsOutOfTheOutlineUnoutlined()
        {
            // Act
            var definition = EntityDefinition.FromDefinitionJson(WearableJson("\"outlineCompatible\":false,"));

            // Assert
            Assert.IsFalse(definition.OutlineCompatible);
        }

        [TestCase("\"useVertexColor\":true,", true)]
        [TestCase("\"useVertexColor\":false,", false)]
        [TestCase("", false)]
        [TestCase("\"useVertexColor\":null,", false)]
        [TestCase("\"useVertexColor\":\"true\",", false)]
        [TestCase("\"useVertexColor\":1,", false)]
        [TestCase("\"useVertexColor\":[true],", false)]
        public void UseTheVertexColorsOfABuilderDefinitionOnlyForABooleanTrue(string field, bool expected)
        {
            // Act
            var definition = EntityDefinition.FromDefinitionJson(WearableJson(field));

            // Assert
            Assert.AreEqual(expected, definition.UseVertexColor);
            Assert.AreEqual("earring", definition.Category);
        }

        [TestCase(",\"useVertexColor\":true", true)]
        [TestCase(",\"useVertexColor\":false", false)]
        [TestCase("", false)]
        [TestCase(",\"useVertexColor\":null", false)]
        [TestCase(",\"useVertexColor\":\"true\"", false)]
        [TestCase(",\"useVertexColor\":1", false)]
        [TestCase(",\"useVertexColor\":[true]", false)]
        public void UseTheVertexColorsOfADeployedEntityOnlyForABooleanTrue(string field, bool expected)
        {
            // Arrange
            var json = "{\"pointers\":[\"urn:test:earrings\"],\"type\":\"wearable\",\"content\":[]," +
                       "\"metadata\":{\"data\":{\"category\":\"earring\"" + field + ",\"representations\":[]}}}";

            // Act
            var definition = EntityDefinition.FromActiveEntity(JsonConvert.DeserializeObject<ActiveEntity>(json));

            // Assert
            Assert.AreEqual(expected, definition.UseVertexColor);
            Assert.AreEqual("earring", definition.Category);
        }

        [Test]
        public void MatchADefinitionOfTheSameFiles()
        {
            // Arrange
            var loaded = EntityDefinition.FromDefinitionJson(WearableJson(""));
            var requested = EntityDefinition.FromDefinitionJson(WearableJson(""));

            // Act
            var same = loaded.HasSameContent(requested);

            // Assert
            Assert.IsTrue(same);
        }

        [Test]
        public void TellApartTheSameItemWithAReplacedModel()
        {
            // Arrange
            var loaded = EntityDefinition.FromDefinitionJson(WearableJson(""));
            var replaced = EntityDefinition.FromDefinitionJson(WearableJson("", "QmReplaced"));

            // Act
            var same = loaded.HasSameContent(replaced);

            // Assert
            Assert.AreEqual(loaded.URN, replaced.URN);
            Assert.IsFalse(same);
        }

        private static string WearableJson(string outlineField, string modelHash = "QmFake") =>
            "{\"id\":\"urn:test:earrings\",\"data\":{\"category\":\"earring\"," + outlineField +
            "\"representations\":[{\"bodyShapes\":[\"" + WearablesConstants.BODY_SHAPE_MALE + "\"]," +
            "\"mainFile\":\"m.glb\",\"contents\":[{\"key\":\"m.glb\",\"url\":\"https://example.com/" + modelHash + "\"}]}]}}";
    }
}
