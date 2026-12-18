// The bar's position: the horizontal centre and the top it keeps, inside the work area.
namespace Piloto.Bar;

/// <summary>
/// The bar's position: keeps the horizontal centre and the top where the bar is and keeps it inside the work
/// area. Used by CapsuleFrame on every repositioning.
/// </summary>
internal sealed class BarBounds
{
    private double center;
    private int top;
    private Rectangle? last;
    /// <summary>
    /// Computes the bar's rectangle (96-dpi units) in a work area: width 360 (480 with settings), height between 62
    /// and 670. Without current, centres it 12 units below the top; a bar the user moved becomes the new reference.
    /// </summary>
    public Rectangle Place(Rectangle area, Rectangle? current, double height, bool settings=false)
    {
        int w=Math.Min(area.Width,settings?480:360);
        int h=Math.Min(area.Height,(int)Math.Clamp(Math.Ceiling(height),62,670));
        if(current is not Rectangle rect) {
            center=area.Left+area.Width/2d;
            top=area.Top+12;
        } else if(rect.Location!=last?.Location){
            center=rect.Left+rect.Width/2d;
            top=rect.Top;
        }
        int left=Math.Clamp((int)Math.Floor(center-w/2d+.5),area.Left,area.Right-w);
        int y=Math.Clamp(top,area.Top,area.Bottom-h);
        var result=new Rectangle(left,y,w,h);
        last=result;
        return result;
    }
}
