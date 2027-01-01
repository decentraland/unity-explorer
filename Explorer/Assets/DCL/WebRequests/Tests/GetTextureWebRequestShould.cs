using CommunicationData.URLHelpers;
using DCL.Multiplayer.Connections.DecentralandUrls;
using NSubstitute;
using NUnit.Framework;
using System;
using UnityEngine.Networking;

namespace DCL.WebRequests.Tests
{
    public class GetTextureWebRequestShould
    {
        private const string URL = "https://example.com/a.png";

        private const string CONVERTER_URL_TEMPLATE = "https://converter.invalid/convert?url={0}";
        private const string CONVERTED_URL = "https://converter.invalid/convert?url=https%3A%2F%2Fexample.com%2Fa.png";

        [TearDown]
        public void TearDown()
        {
            KtxNativeSupport.Reset();
        }

        [TestCase(TextureType.Albedo, CONVERTED_URL)]
        [TestCase(TextureType.NormalMap, CONVERTED_URL + "&imageFormat=png")]
        [TestCase(TextureType.Skybox, CONVERTED_URL + "&imageFormat=uastc_skybox")]
        public void NameTheConversionForTheTextureType_WhenRoutedToTheConverter(TextureType textureType, string expectedUrl)
        {
            // Arrange
            KtxNativeSupport.probeOverride = static () => true;
            IDecentralandUrlsSource urlsSource = Substitute.For<IDecentralandUrlsSource>();
            urlsSource.Url(DecentralandUrl.MediaConverter).Returns(CONVERTER_URL_TEMPLATE);

            // Act
            using UnityWebRequest request = GetTextureWebRequest.Initialize(URL, new GetTextureArguments(textureType), urlsSource, true).UnityWebRequest;

            // Assert
            Assert.AreEqual(expectedUrl, request.url);
        }

        [TestCase(true, true, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        public void RequestPublicHttpImageOnlyFromTheConverter(bool isConverterEnabled, bool useKtx, bool expected)
        {
            // Arrange
            KtxNativeSupport.probeOverride = static () => true;
            IDecentralandUrlsSource urlsSource = Substitute.For<IDecentralandUrlsSource>();
            urlsSource.Url(DecentralandUrl.MediaConverter).Returns(CONVERTER_URL_TEMPLATE);
            var arguments = new CommonArguments(URLAddress.FromString("http://example.com/a.png"), allowedSchemes: CommonArguments.SchemePolicy.HttpsOrConverted);

            // Act
            using UnityWebRequest request = GetTextureWebRequest.Initialize(arguments.URL, new GetTextureArguments(TextureType.Albedo, useKtx), urlsSource, isConverterEnabled).UnityWebRequest;

            // Assert
            if (expected) Assert.DoesNotThrow(() => arguments.ValidateUrl(request.url));
            else Assert.Throws<InvalidOperationException>(() => arguments.ValidateUrl(request.url));
        }

        [TestCase(TextureType.NormalMap)]
        [TestCase(TextureType.Skybox)]
        public void KeepTheOriginalUrl_WhenNotRoutedToTheConverter(TextureType textureType)
        {
            using UnityWebRequest request = GetTextureWebRequest.Initialize(URL, new GetTextureArguments(textureType), Substitute.For<IDecentralandUrlsSource>(), false).UnityWebRequest;

            Assert.AreEqual(URL, request.url);
        }

        [Test]
        public void SetRedirectLimitZero_WhenRedirectsAreDisabled()
        {
            var arguments = new GetTextureArguments(TextureType.Albedo, useKtx: false, disableRedirects: true);

            using UnityWebRequest request = GetTextureWebRequest.Initialize(URL, arguments, Substitute.For<IDecentralandUrlsSource>(), false).UnityWebRequest;

            Assert.AreEqual(0, request.redirectLimit);
        }

        [Test]
        public void KeepDefaultRedirectLimit_WhenRedirectsAreNotDisabled()
        {
            var arguments = new GetTextureArguments(TextureType.Albedo, useKtx: false);

            using UnityWebRequest request = GetTextureWebRequest.Initialize(URL, arguments, Substitute.For<IDecentralandUrlsSource>(), false).UnityWebRequest;

            Assert.Greater(request.redirectLimit, 0);
        }

        [Test]
        public void DecodeNonReadableTextureOffMainThread_WhenRequested()
        {
            // Arrange
            var arguments = new GetTextureArguments(TextureType.Albedo, useKtx: false, decodeOffMainThread: true);

            // Act
            using UnityWebRequest request = GetTextureWebRequest.Initialize(URL, arguments, Substitute.For<IDecentralandUrlsSource>(), false).UnityWebRequest;

            // Assert
            Assert.IsInstanceOf<DownloadHandlerTexture>(request.downloadHandler);
        }

        [Test]
        public void BufferBody_WhenOffMainThreadDecodeIsNotRequested()
        {
            // Arrange
            var arguments = new GetTextureArguments(TextureType.Albedo, useKtx: false);

            // Act
            using UnityWebRequest request = GetTextureWebRequest.Initialize(URL, arguments, Substitute.For<IDecentralandUrlsSource>(), false).UnityWebRequest;

            // Assert
            Assert.IsInstanceOf<DownloadHandlerBuffer>(request.downloadHandler);
        }
    }
}
