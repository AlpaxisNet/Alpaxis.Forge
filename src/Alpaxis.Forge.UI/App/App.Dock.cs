using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private (string Tab, PointI At)? _columnDrag;
	private RectI _studioBody;

	/// <summary>Whether the explorer is at the right side of the window.</summary>
	public bool ExplorerRight { get; set; }

	/// <summary>The place of the explorer at one side of the window.</summary>
	private RectI ColumnAt(RectI body, bool right)
	{
		var width = IsStrip ? _stripWidth : Math.Max(_columnLeast, Math.Min(ExplorerWidth < _columnLeast && TutorialShown ? 250 : ExplorerWidth, body.Dx - (Compact ? 280 : 600)));
		return right ? RectI.From(body.Max.X - width, body.Min.Y, body.Max.X, body.Max.Y) : RectI.From(body.Min.X, body.Min.Y, body.Min.X + width, body.Max.Y);
	}

	private void DockExplorer(bool right)
	{
		ExplorerRight = right;
		SaveSettings();
	}

	/// <summary>Lets a tab of the explorer's heading be dragged to the other side of the window and gives it a menu; true when a drag ended, which is no click on the tab.</summary>
	private bool HoldColumn(UiContext c, string tab, ClickInfo info, PointI corner, ServerTab? server = null)
	{
		if (info.RightClick)
		{
			_explorerItems.Clear();
			AddItem(ExplorerRight ? "Move to the Left Side" : "Move to the Right Side", () => DockExplorer(!ExplorerRight));
			AddItem("Hide Explorer", ToggleExplorer);
			if (server is not null)
			{
				if (Host.CanOpenWindows)
				{
					AddItem("Open in a Window", () =>
					{
						ShowServer(server);
						_columnShowsObjects = false;
						OpenColumn();
					});
				}
				AddLine();
				if (!server.Connection.IsOpen)
					AddItem("Reconnect", () => Reconnect(server));
				AddIconChoices(server.Info);
				AddItem("Debug Information", () => OpenDebugInfo(server));
				AddItem("Disconnect", () => AskToClose(server));
			}
			ShowItems(c, info.Position + corner);
		}
		var way = info.Position - info.Origin;
		if ((info.Dragging && Math.Max(Math.Abs(way.X), Math.Abs(way.Y)) > c.Dp(12)) || (_columnDrag?.Tab == tab && (info.Pressed || info.Released)))
			_columnDrag = (tab, info.Position + corner);
		if (_columnDrag is not { } drag || drag.Tab != tab)
			return false;
		c.Invalidate();
		if (info.Pressed)
			return false;
		_columnDrag = null;
		if (info.Released && ToTheRight(drag.At) != ExplorerRight)
			DockExplorer(!ExplorerRight);
		return info.Released;
	}

	private bool ToTheRight(PointI at) => at.X > _studioBody.Min.X + _studioBody.Dx / 2;

	/// <summary>Shows where the explorer goes when it is let go.</summary>
	private void DrawColumnDrag(UiContext c)
	{
		if (_columnDrag is not { } drag)
			return;
		var place = ColumnAt(_studioBody, ToTheRight(drag.At));
		c.MarkRect("explorer.dock", place);
		c.Fill(place, c.Th.Accent.WithAlpha(0x30));
		c.Stroke(place, 2, c.Th.Accent);
	}
}
