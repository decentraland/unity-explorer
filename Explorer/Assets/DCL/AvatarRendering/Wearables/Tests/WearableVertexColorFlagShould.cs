using DCL.AvatarRendering.Wearables.Components;
using DCL.AvatarRendering.Wearables.Helpers;
using ECS.StreamableLoading.Common.Components;
using Newtonsoft.Json;
using NUnit.Framework;

namespace DCL.AvatarRendering.Wearables.Tests
{
    public class WearableVertexColorFlagShould
    {
        [TestCase(", \"useVertexColor\": true", true)]
        [TestCase(", \"useVertexColor\": false", false)]
        [TestCase("", false)]
        [TestCase(", \"useVertexColor\": null", false)]
        [TestCase(", \"useVertexColor\": \"true\"", false)]
        [TestCase(", \"useVertexColor\": 1", false)]
        [TestCase(", \"useVertexColor\": [true]", false)]
        [TestCase(", \"useVertexColor\": {\"value\": true}", false)]
        public void ReadOnlyABooleanTrueAsOn(string flagJson, bool expected)
        {
            // Arrange
            var json = $"{{\"id\": \"wearable\", \"metadata\": {{\"data\": {{\"category\": \"hat\"{flagJson}, \"hides\": [\"hair\"]}}}}}}";

            // Act
            WearableDTO? dto = JsonConvert.DeserializeObject<WearableDTO>(json);

            if (dto == null)
            {
                Assert.Fail("The wearable did not deserialize.");
                return;
            }

            var wearable = new Wearable(new StreamableLoadingResult<WearableDTO>(dto));

            // Assert
            Assert.AreEqual(expected, wearable.UsesVertexColor());

            Assert.AreEqual("hat", dto.metadata.data.category);
            CollectionAssert.AreEqual(new[] { "hair" }, dto.metadata.data.hides);
        }
    }
}
