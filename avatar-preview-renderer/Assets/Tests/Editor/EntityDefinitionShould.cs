using Data;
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

        [Test]
        public void TellApartTheSameItemThatOptedOutOfTheOutline()
        {
            // Arrange
            var loaded = EntityDefinition.FromDefinitionJson(WearableJson(""));
            var optedOut = EntityDefinition.FromDefinitionJson(WearableJson("\"outlineCompatible\":false,"));

            // Act
            var same = loaded.HasSameContent(optedOut);

            // Assert
            Assert.IsFalse(same);
        }

        private static string WearableJson(string outlineField, string modelHash = "QmFake") =>
            "{\"id\":\"urn:test:earrings\",\"data\":{\"category\":\"earring\"," + outlineField +
            "\"representations\":[{\"bodyShapes\":[\"" + WearablesConstants.BODY_SHAPE_MALE + "\"]," +
            "\"mainFile\":\"m.glb\",\"contents\":[{\"key\":\"m.glb\",\"url\":\"https://example.com/" + modelHash + "\"}]}]}}";
    }
}
