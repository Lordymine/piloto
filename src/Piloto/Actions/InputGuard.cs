namespace Piloto.Actions;

/// <summary>
/// The pointer tolerance that decides whether the person took control during an action.
/// </summary>
/// <remarks>
/// Used by <c>ActionContext.Check</c> (Moved), by <c>Desktop/DesktopDriver</c> (Align, Typing), by the takeover
/// watch of <c>ActionService</c> (Watch) and by the preferences (Mode). Limits in logical pixels:
/// controller 16, standard 10, sensitive 5.
/// </remarks>
internal static class InputGuard
{
    /// <summary>Normalizes a tolerance mode; an unknown value becomes <c>standard</c> on Windows (<c>sensitive</c> elsewhere).</summary>
    public static string Mode(object? value,string platform="win32") =>
        value is "independent" or "controller" or "standard" or "sensitive" ? (string)value : platform=="win32"?"standard":"sensitive";
    static int Limit(string? mode)=>Mode(mode) switch{"controller"=>16,"standard"=>10,_=>5};
    static double Distance(double x,double y,Point point)=>double.Hypot(point.X-x,point.Y-y);
    /// <summary>The pointer moved away from the target beyond the mode's limit (Euclidean distance, in logical pixels).</summary>
    public static bool Moved(string? mode,Point target,Point current)=>Distance(target.X,target.Y,current)>Limit(mode);
    /// <summary>
    /// Creates a movement watcher: the returned function takes (point, time in ms) and returns true when the pointer moved
    /// beyond the limit (at least 6 px). In controller mode it tolerates slow drift, but no more than 64 px from the origin.
    /// </summary>
    public static Func<Point,long,bool> Watch(string mode){
        int limit=Math.Max(6,Limit(mode));
        Point? origin=null;
        double x=0,y=0;
        long previous=0;
        return (point,now)=>{
            if(origin is not Point start){origin=point;x=point.X;y=point.Y;previous=now;return false;}
            double delta=Distance(x,y,point);
            if(delta>limit)return true;
            if(mode=="controller"){
                if(Distance(start.X,start.Y,point)>64)return true;
                double allowance=Math.Clamp(now-previous,0,150)/40d;
                previous=now;
                double fraction=delta==0?0:Math.Min(1,allowance/delta);
                x+=(point.X-x)*fraction;
                y+=(point.Y-y)*fraction;
            }
            return false;
        };
    }
    /// <summary>
    /// Brings the pointer to the target: moves, reads back and, if it stayed within the tolerance, tries once more; otherwise throws
    /// "Paused · The pointer moved off target".
    /// </summary>
    public static void Align(Point target,Point current,Func<Point,Point> physical,Func<Point> read,Action<Point> move,string? mode=null,
        Func<Point,Point>? logical=null){
        logical??=p=>p;
        if(current==target)return;
        Point destination=physical(target);
        move(destination);
        Point observed=read();
        if(observed==target)return;
        if(!string.IsNullOrEmpty(mode)&&!Moved(mode,logical(target),logical(observed))){
            move(destination);
            if(read()==target)return;
        }
        throw new InvalidOperationException("Paused · The pointer moved off target");
    }
    /// <summary>Some key (8–222, except the 0xC3–0xDA game controller range) is held down: the person is typing.</summary>
    public static bool Typing(Func<int,short> held){
        for(int key=8;key<223;key++){
            if(key is >=0xc3 and <=0xda)continue;
            if(held(key)<0)return true;
        }
        return false;
    }
}
