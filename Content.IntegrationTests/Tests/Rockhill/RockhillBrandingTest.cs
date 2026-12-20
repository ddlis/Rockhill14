using Content.Client.MainMenu.UI;
using Content.IntegrationTests.Tests.Interaction;
using Robust.Client;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillBrandingTest : InteractionTest
{
    [Test]
    public async Task EngineManifestAndMainMenuUseRockhillAssets()
    {
        Assert.That(Server.ResolveDependency<IConfigurationManager>().GetCVar(CVars.GameHostName), Is.EqualTo("Rockhill 14"));
        await Client.WaitAssertion(() =>
        {
            var game = Client.ResolveDependency<IGameController>();
            var resources = Client.ResolveDependency<IResourceCache>();
            Assert.That(game.GameTitle(), Is.EqualTo("Rockhill 14"));
            Assert.That(game.WindowIconSet(), Is.EqualTo("/Textures/Rockhill/Branding/Icon"));
            Assert.That(game.SplashLogo(), Is.EqualTo("/Textures/Rockhill/Branding/redmoon-startup.png"));
            var logo = resources.GetResource<TextureResource>(game.SplashLogo()).Texture;
            foreach (var size in new[] { 16, 32, 48, 64 })
            {
                var icon = resources.GetResource<TextureResource>($"{game.WindowIconSet()}/icon-{size}.png").Texture;
                Assert.That(icon.Width, Is.EqualTo(size));
                Assert.That(icon.Height, Is.EqualTo(size));
            }
            var menu = new MainMenuControl(resources, Client.ResolveDependency<IConfigurationManager>());
            Assert.That(menu.FindControl<Label>("TitleLabel").Text, Is.EqualTo("Rockhill 14"));
            Assert.That(menu.FindControl<TextureRect>("StartupArt").Texture, Is.SameAs(logo));
        });
    }
}
