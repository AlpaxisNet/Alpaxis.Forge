using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Where the tabs of the documents are; empty while none are drawn.</summary>
	private RectI _docTabs;

	private static FloatWindow? PanelOf(Doc doc) => doc.Panel as FloatWindow;

	private Doc? PanelTab(string kind, string server) => Docs.Find(doc => PanelOf(doc) is { } panel && panel.Kind == kind && panel.Server == server);

	/// <summary>Whether something that can be a tab or a window is seen now.</summary>
	private bool PanelShown(string kind, string server) => _floats.Exists(window => window.Kind == kind && window.Server == server) || (PanelTab(kind, server) is { } tab && (tab == _activeDoc || tab.View?.Now.Shown == tab));

	/// <summary>Opens something in a tab, or shows its tab or window when it is open already.</summary>
	private void OpenPanel(FloatWindow panel)
	{
		CloseModals();
		if (_floats.Find(window => window.Kind == panel.Kind && window.Server == panel.Server) is { } window)
			OpenFloat(window);
		else if (PanelTab(panel.Kind, panel.Server) is { } tab)
			(Active, PanelOf(tab)!.WantsKeys) = (Docs.IndexOf(tab), true);
		else if (Compact && Host.CanOpenWindows)
			OpenFloat(panel);
		else
			DockPanel(panel);
		Host.RequestFrame();
	}

	/// <summary>Makes a window a tab.</summary>
	private void DockPanel(FloatWindow panel)
	{
		_floats.Remove(panel);
		panel.WantsKeys = true;
		Docs.Add(new Doc { Kind = DocKind.Panel, Title = panel.Name, Panel = panel });
		Active = Docs.Count - 1;
		Host.RequestFrame();
	}

	/// <summary>Makes a tab a window whose title lies at a place, or at the usual one.</summary>
	private void PopOut(UiContext c, Doc doc, PointI? at)
	{
		if (PanelOf(doc) is not { } panel)
			return;
		doc.Panel = null;
		CloseDoc(Docs.IndexOf(doc));
		panel.Rect = default;
		if (at is { } place)
		{
			var size = _floatSizes.TryGetValue(panel.Kind, out var last) ? last : new PointI(c.Dp(panel.Size.X), c.Dp(panel.Size.Y));
			var corner = place - new PointI(c.Dp(60), c.Dp(13));
			panel.Rect = new RectI(corner, corner + size);
		}
		OpenFloat(panel);
	}

	private void DrawPanel(UiContext c, RectI r, FloatWindow panel)
	{
		if (panel.WantsKeys && !KeysHeld)
		{
			panel.WantsKeys = false;
			if (panel.Field is { } field)
				c.Frame.Focus(field);
		}
		c.MarkRect("panel:" + panel.Kind, r);
		c.WithClip(r, () => panel.Draw(c, r));
	}

	/// <summary>Closes the tabs of a kind that belong to a server.</summary>
	private void ClosePanels(string kind, string server)
	{
		while (PanelTab(kind, server) is { } tab)
			CloseDoc(Docs.IndexOf(tab));
	}

	/// <summary>Closes the tabs whose server has no connection any more.</summary>
	private void CloseLeftPanels()
	{
		foreach (var tab in Docs.Where(doc => PanelOf(doc) is { Server: not "" } panel && TabNamed(panel.Server) is null).ToList())
			CloseDoc(Docs.IndexOf(tab));
	}
}
