using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace DogBrowser.App.Controls;

/// <summary>A grip that shows the left-right resize cursor, so people see the sidebar can be dragged.</summary>
public sealed partial class ResizeHandle : Grid
{
    public ResizeHandle()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
    }
}
