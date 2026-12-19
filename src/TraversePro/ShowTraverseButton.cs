using ArcGIS.Desktop.Framework.Contracts;

namespace TraversePro;

internal class ShowTraverseButton : Button
{
    protected override void OnClick() => TraverseDockpaneViewModel.Show();
}
