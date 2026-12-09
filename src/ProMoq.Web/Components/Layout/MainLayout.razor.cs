using ProMoq.Web.Components.Shared;

namespace ProMoq.Web.Components.Layout;

public partial class MainLayout
{
    private AppErrorBoundary? _errorBoundary;

    // The layout gets new parameters on every navigation: clear a previous page's error so the new page renders.
    protected override void OnParametersSet() => _errorBoundary?.Recover();
}
