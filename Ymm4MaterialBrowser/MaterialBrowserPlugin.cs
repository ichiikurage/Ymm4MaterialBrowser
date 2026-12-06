using YukkuriMovieMaker.Plugin;

namespace Ymm4MaterialBrowser;

public sealed class MaterialBrowserPlugin : IToolPlugin
{
    public string Name => "Ymm4MaterialBrowser";

    public Type ViewModelType => typeof(MainViewModel);

    public Type ViewType => typeof(MainView);
}
