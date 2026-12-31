using Cysharp.Threading.Tasks;
using DCL.Donations;
using DCL.Profiles;
using DCL.UI.Buttons;
using DCL.Utilities;
using DCL.Web3.Authenticators;
using DCL.Web3.Identities;
using NSubstitute;
using NUnit.Framework;
using System.Threading;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace DCL.AuthenticationScreenFlow.Tests
{
    /// <summary>Runs on the shipped popup prefab, including the types of its buttons.</summary>
    [TestFixture]
    public class Web3ConfirmationPopupShould
    {
        private const string PREFAB_PATH = "Assets/DCL/AuthenticationScreenFlow/Assets/Prefabs/Web3ConfirmationPopup.prefab";
        private const string RECIPIENT = "0x2222222222222222222222222222222222222222";
        private const string MANA_CONTRACT = "0xa1c57f48f0deb89f569dfbe6e2b7f46d33606fd4";

        // transfer(RECIPIENT, 5 * 10^18)
        private const string FIVE_MANA_TRANSFER =
            "0xa9059cbb"
            + "0000000000000000000000002222222222222222222222222222222222222222"
            + "0000000000000000000000000000000000000000000000004563918244f40000";

        private Web3ConfirmationPopupView view = null!;
        private IProfileRepository profileRepository = null!;
        private IDonationsService donationsService = null!;
        private Web3ConfirmationPopupController controller = null!;
        private CancellationTokenSource cts = null!;
        private bool isWalletActive;

        [SetUp]
        public void SetUp()
        {
            view = Object.Instantiate(AssetDatabase.LoadAssetAtPath<Web3ConfirmationPopupView>(PREFAB_PATH));
            view.gameObject.SetActive(false);

            profileRepository = Substitute.For<IProfileRepository>();
            donationsService = Substitute.For<IDonationsService>();
            controller = new Web3ConfirmationPopupController(view, profileRepository, donationsService, Substitute.For<IWeb3IdentityCache>());
            cts = new CancellationTokenSource();
            isWalletActive = true;
        }

        [TearDown]
        public void TearDown()
        {
            cts.Cancel();
            cts.Dispose();
            Object.DestroyImmediate(view.gameObject);
        }

        [Test]
        public void ConfirmThroughApprovalButtons()
        {
            Assert.That(Reference(view, "continueButton"), Is.InstanceOf<ApprovalButton>());
            Assert.That(Reference(Reference(view, "recipientPopup"), "confirmButton"), Is.InstanceOf<ApprovalButton>());
        }

        [Test]
        public void KeepWaitingAfterOnClickIsInvoked()
        {
            // Arrange
            UniTask<bool> result = controller.ShowForResultAsync(new TransactionConfirmationRequest { Method = "personal_sign" }, cts.Token);

            // Act
            ((Button)Reference(view, "continueButton")).onClick.Invoke();

            // Assert
            Assert.That(result.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void RejectWhenCancelIsClicked()
        {
            // Arrange
            UniTask<bool> result = controller.ShowForResultAsync(new TransactionConfirmationRequest { Method = "personal_sign" }, cts.Token);

            // Act
            ((Button)Reference(view, "cancelButton")).onClick.Invoke();

            // Assert
            Assert.That(result.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(result.GetAwaiter().GetResult(), Is.False);
        }

        [Test]
        public void CountAsAnApprovalWhileOpen()
        {
            controller.ShowForResultAsync(new TransactionConfirmationRequest { Method = "personal_sign" }, cts.Token).Forget();
            Assert.That(ApprovalButton.IsAnyShown, Is.True);

            cts.Cancel();
            Assert.That(ApprovalButton.IsAnyShown, Is.False);
        }

        [Test]
        public void NameTheAmountAndRecipientOfAnInternalTransfer()
        {
            // Act
            controller.ShowForResultAsync(InternalRequest(MANA_CONTRACT, FIVE_MANA_TRANSFER), cts.Token).Forget();

            // Assert
            var description = (TMP_Text)Reference(view, "description");
            Assert.That(description.gameObject.activeInHierarchy, Is.True);
            Assert.That(description.text, Does.Contain("5 <sprite name=\"Mana\">"));
            Assert.That(description.text, Does.Contain(RECIPIENT));
            Assert.That(description.spriteAsset, Is.Not.Null, "without a sprite asset the MANA symbol does not render");
        }

        [Test]
        public void HideTheDescriptionOfAnInternalRequestItCannotSummarize()
        {
            // Act
            controller.ShowForResultAsync(InternalRequest(MANA_CONTRACT, "0x23b872dd"), cts.Token).Forget();

            // Assert
            Assert.That(((TMP_Text)Reference(view, "description")).gameObject.activeInHierarchy, Is.False);
        }

        [TestCase(null, "0 ETH")]
        [TestCase("0xde0b6b3a7640000", "1 ETH")]
        [TestCase("0x1bc16d674ec80000", "2 ETH")]
        public void ShowTheNativeAmountOfAContractCallAsItsCost(string? value, string expected)
        {
            // Act
            controller.ShowForResultAsync(new TransactionConfirmationRequest { Method = "eth_sendTransaction", To = MANA_CONTRACT, Value = value, Data = "0x23b872dd" }, cts.Token).Forget();

            // Assert
            var cost = (TMP_Text)Reference(view, "costValue");
            Assert.That(cost.gameObject.activeInHierarchy, Is.True);
            Assert.That(cost.text, Is.EqualTo(expected));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OpenAfterTheProfileLookupOnlyForTheActiveWallet(bool isStillActive)
        {
            // Arrange
            var lookup = new UniTaskCompletionSource<ProfileTier?>();
            profileRepository.GetAsync(string.Empty, 0, null, default, false, default, default).ReturnsForAnyArgs(lookup.Task);

            UniTask<bool> result = controller.ShowForResultAsync(SceneTransfer(), cts.Token);
            Assert.That(result.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(view.gameObject.activeSelf, Is.False);

            // Act
            isWalletActive = isStillActive;
            lookup.TrySetResult(null);

            // Assert
            AssertOpen(isStillActive, result);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OpenAfterTheSceneNameLookupOnlyForTheActiveWallet(bool isStillActive)
        {
            // Arrange
            var lookup = new UniTaskCompletionSource<string>();
            donationsService.DonationsEnabledCurrentScene.Returns(new ReactiveProperty<(bool, string?, Vector2Int?)>((true, RECIPIENT, Vector2Int.zero)));
            donationsService.GetSceneNameAsync(default, default).ReturnsForAnyArgs(lookup.Task);

            UniTask<bool> result = controller.ShowForResultAsync(SceneTransfer(), cts.Token);
            Assert.That(result.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(view.gameObject.activeSelf, Is.False);

            // Act
            isWalletActive = isStillActive;
            lookup.TrySetResult("Test Scene");

            // Assert
            AssertOpen(isStillActive, result);
        }

        private void AssertOpen(bool isOpen, UniTask<bool> result)
        {
            Assert.That(view.gameObject.activeSelf, Is.EqualTo(isOpen));
            Assert.That(result.Status, Is.EqualTo(isOpen ? UniTaskStatus.Pending : UniTaskStatus.Succeeded));

            if (!isOpen)
                Assert.That(result.GetAwaiter().GetResult(), Is.False);
        }

        private TransactionConfirmationRequest SceneTransfer() =>
            new () { Method = "eth_sendTransaction", To = MANA_CONTRACT, Data = FIVE_MANA_TRANSFER, IsWalletActive = () => isWalletActive };

        private static TransactionConfirmationRequest InternalRequest(string to, string data) =>
            new () { Method = "eth_sendTransaction", To = to, Data = data, HideDescription = true, HideDetailsPanel = true };

        private static Object Reference(Object owner, string field)
        {
            using var serialized = new SerializedObject(owner);
            return serialized.FindProperty(field).objectReferenceValue;
        }
    }
}
