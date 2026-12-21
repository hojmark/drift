using System.Collections;
using Drift.Cli.Commands.Scan.Models;
using Spectre.Console;

namespace Drift.Cli.Commands.Scan.Interactive.Ui;

internal class ScanGroupView( Func<uint> height ) : IEnumerable<Tree> {
  private readonly Lock _groupLock = new();
  private uint _scrollOffset;

  public List<ScanGroup> Groups {
    private get;
    set {
      lock ( _groupLock ) {
        field = value;
        if ( field.FirstOrDefault( group => group.Key == Selected ) == null ) {
          Selected = field.FirstOrDefault()?.Key;
        }

        if ( MaxScrollOffset == 0 ) {
          ScrollOffset = 0;
        }
      }
    }
  } = [];

  public string DebugData {
    get {
      var selectedGroup = Groups.FirstOrDefault( group => group.Key == Selected );
      var selectedIndex = -1;

      if ( selectedGroup != null ) {
        selectedIndex = Groups.IndexOf( selectedGroup );
      }

      return
        $"{nameof(ScrollOffset)}: {ScrollOffset}, {nameof(MaxScrollOffset)}: {MaxScrollOffset}, TotalHeight: {Groups.GetHeight()}, ViewportHeight: {height()}, SelectedIndex: {selectedIndex}";
    }
  }

  // Note: allow setting negative values; values outside the range will be clamped
  internal int ScrollOffset {
    get {
      return (int) _scrollOffset;
    }

    set {
      _scrollOffset = (uint) Math.Clamp( value, 0, MaxScrollOffset );
    }
  }

  private uint MaxScrollOffset => (uint) Math.Max( 0, Groups.GetHeight() - height() );

  private string? Selected {
    get;
    set;
  }

  public void ToggleSelected() {
    lock ( _groupLock ) {
      var group = Groups.FirstOrDefault( item => item.Key == Selected );
      if ( group != null ) {
        group.IsExpanded = !group.IsExpanded;
      }
    }
  }

  public void SelectNext() {
    lock ( _groupLock ) {
      var group = Groups.FirstOrDefault( item => item.Key == Selected );
      if ( group == null ) {
        return;
      }

      var index = Groups.IndexOf( group );
      var nextIndex = index + 1;

      if ( nextIndex < Groups.Count ) {
        Selected = Groups[nextIndex].Key;
      }
    }
  }

  public void SelectPrevious() {
    lock ( _groupLock ) {
      var group = Groups.FirstOrDefault( item => item.Key == Selected );
      if ( group == null ) {
        return;
      }

      var index = Groups.IndexOf( group );
      var previousIndex = index - 1;

      if ( previousIndex >= 0 ) {
        Selected = Groups[previousIndex].Key;
      }
    }
  }

  public IEnumerator<Tree> GetEnumerator() {
    lock ( _groupLock ) {
      var snapshot = Groups.ToList();
      // TODO Hack; implement IRenderable to provide the right size. Note that other layout changes may make _scrollOffset invalid.
      var offset = Math.Min( _scrollOffset, MaxScrollOffset );
      return TreeRenderer.Render( snapshot, Selected, height(), offset ).GetEnumerator();
    }
  }

  IEnumerator IEnumerable.GetEnumerator() {
    return GetEnumerator();
  }
}