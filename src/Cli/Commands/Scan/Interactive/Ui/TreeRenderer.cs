using Drift.Cli.Commands.Scan.Models;
using Spectre.Console;

namespace Drift.Cli.Commands.Scan.Interactive.Ui;

internal static class TreeRenderer {
  internal static IEnumerable<Tree> Render(
    List<ScanGroup> groups,
    string? selectedGroup,
    uint viewPortHeight,
    uint scrollOffset,
    bool showAccordionSymbols = true
  ) {
    var trees = new List<Tree>();
    var viewport = new Viewport( scrollOffset, viewPortHeight );
    int currentRow = 0;
    int renderedRows = 0;

    for ( var i = 0; i < groups.Count; i++ ) {
      var group = groups[i];
      renderedRows += RenderVisibleGroup(
        trees, groups, group, group.Key == selectedGroup, showAccordionSymbols, viewport, currentRow, renderedRows
      );
      currentRow += group.GetHeight();

      if ( showAccordionSymbols && group.IsExpanded && i < groups.Count - 1 ) {
        renderedRows += RenderSeparator( trees, viewport, currentRow, renderedRows );
        currentRow++;
      }
    }

    return trees;
  }

  private static int RenderVisibleGroup(
    List<Tree> trees,
    List<ScanGroup> groups,
    ScanGroup group,
    bool isSelected,
    bool showAccordionSymbols,
    Viewport viewport,
    int currentRow,
    int renderedRows
  ) {
    var treeHeight = group.GetHeight();
    if ( !viewport.Intersects( currentRow, treeHeight ) ) {
      return 0;
    }

    var startRow = (int) Math.Max( 0, viewport.Offset - currentRow );
    var remainingRows = (int) ( viewport.Height - renderedRows );
    var maxDeviceRows = Math.Min( remainingRows - 1, treeHeight - 1 - startRow );

    if ( startRow == 0 && maxDeviceRows >= 0 ) {
      trees.Add( BuildTree( group, groups, isSelected, showAccordionSymbols, maxDeviceRows ) );
      return Math.Min( treeHeight, remainingRows );
    }

    if ( startRow == 0 || startRow >= treeHeight || !group.IsExpanded ) {
      return 0;
    }

    var devicesToSkip = startRow - 1; // The header is above the viewport.
    var devicesToShow = Math.Min( maxDeviceRows + 1, group.Devices.Count - devicesToSkip );
    if ( devicesToShow <= 0 ) {
      return 0;
    }

    trees.Add( BuildPartialTree( group, groups, devicesToSkip, devicesToShow, showAccordionSymbols ) );
    return devicesToShow;
  }

  private static int RenderSeparator( List<Tree> trees, Viewport viewport, int row, int renderedRows ) {
    if ( !viewport.Contains( row ) || renderedRows >= viewport.Height ) {
      return 0;
    }

    trees.Add( new Tree( " " ).DefaultStyle() );
    return 1;
  }

  private readonly record struct Viewport( uint Offset, uint Height ) {
    public bool Intersects( int row, int height ) => row + height > Offset && row < Offset + Height;

    public bool Contains( int row ) => row >= Offset && row < Offset + Height;
  }

  private static Tree BuildPartialTree(
    ScanGroup group, List<ScanGroup> groups, int skipDevices, int deviceCount, bool truncateVendor
  ) {
    // Create a tree with an empty header since we're showing a continuation
    var tree = new Tree( string.Empty ).DefaultStyle();

    var devices = group.Devices
      .Skip( skipDevices )
      .Take( deviceCount )
      .ToList();

    foreach ( var device in devices ) {
      tree.AddNode( new DeviceRow( device, groups, truncateVendor ) );
    }

    return tree;
  }

  private static Tree DefaultStyle( this Tree tree ) {
    return tree.Guide( TreeGuide.Line );
  }

  private static Tree BuildTree(
    ScanGroup group,
    List<ScanGroup> groups,
    bool isSelected,
    bool showAccordionSymbols,
    int maxDeviceCount
  ) {
    var symbol = showAccordionSymbols
      ? ( group.IsExpanded ? "▾ " : "▸ " )
      : string.Empty;

    string summary =
      $"[grey]({group.Devices.Count} devices)[/]"; // +
    // $"{group.Devices.Count( d => d.IsOnline )} online, " +
    // $"{group.Devices.Count( d => !d.IsOnline )} offline)[/]";

    string header = $"{symbol}{Markup.Escape( group.Name )}";
    string formattedHeader = isSelected
      ? $"[black on yellow]{header}[/] {summary}"
      : $"[cyan]{header}[/] {summary}";

    var tree = new Tree( formattedHeader ).DefaultStyle();

    if ( !group.IsExpanded ) {
      return tree;
    }

    var isTruncated = maxDeviceCount < group.Devices.Count;
    // The ellipsis itself occupies a row in the viewport.
    var visibleDevices = isTruncated ? Math.Max( 0, maxDeviceCount - 1 ) : maxDeviceCount;
    foreach ( var device in group.Devices.Take( visibleDevices ) ) {
      tree.AddNode( new DeviceRow( device, groups, showAccordionSymbols ) );
    }

    if ( isTruncated && maxDeviceCount > 0 ) {
      tree.AddNode( "[grey]...[/]" );
    }

    return tree;
  }
}