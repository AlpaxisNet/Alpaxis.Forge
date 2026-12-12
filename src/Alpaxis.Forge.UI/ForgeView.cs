using Alpaxis.Forge.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Alpaxis.Forge.UI;

public sealed class ForgeView(IForgeStorage storage) : Control
{
	public IForgeStorage Storage { get; } = storage;

	public override void Render(DrawingContext context) => context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x1a, 0x1a, 0x1a)), new Rect(Bounds.Size));
}
