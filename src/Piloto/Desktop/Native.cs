// Win32 keyboard and text
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Piloto.Compat;
namespace Piloto.Desktop;
/// <summary>The Windows keyboard via SendInput: shortcuts, Unicode text and prepared strokes.</summary>
/// <remarks>Drives the real keyboard: the keys go to the foreground window.</remarks>
internal static class Native{
    static readonly Dictionary<string,ushort> Keys=new(){
        ["enter"]=13,["tab"]=9,["space"]=32,["escape"]=27,["backspace"]=8,["delete"]=46,
        ["left"]=37,["right"]=39,["down"]=40,["up"]=38,["home"]=36,["end"]=35,["pageup"]=33,["pagedown"]=34,
        ["primary"]=17,["ctrl"]=17,["shift"]=16,["alt"]=18,["meta"]=91,
        ["-"]=189,["="]=187,[","]=188,["."]=190,["/"]=191,["["]=219,["]"]=221
    };
    static readonly Regex Pattern=new(Js.Re(
        @"\A(?:(?:primary|ctrl|alt|shift|meta)\s*\+\s*){0,4}(?:[a-z0-9,./=\[\]-]|space|enter|tab|escape|backspace|delete|home|end|left|" +
        @"right|up|down|pageup|pagedown)\z"),RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    /// <summary>True when the text is an accepted shortcut (up to 4 modifiers and one key, e.g. "ctrl+shift+t").</summary>
    public static bool IsChord(string? text)=>text!=null&&Pattern.IsMatch(text);
    /// <summary>A keyboard event: virtual-key code, scan code and KEYBDINPUT flags (1 = extended, 2 = key up, 4 = Unicode).</summary>
    internal record struct Stroke(ushort Key,ushort Scan,uint Flags);
    /// <summary>
    /// Converts a shortcut into the strokes that press and release it (released in reverse order). Throws InvalidDataException if it is
    /// not a valid shortcut.
    /// </summary>
    public static Stroke[] Chord(string spec){
        spec=spec switch{"Esc"=>"escape","Ctrl++"=>"ctrl+=",_=>spec};
        if(!IsChord(spec))throw new InvalidDataException("Invalid shortcut.");
        var codes=spec.ToLowerInvariant().Split('+').Select(Js.Trim)
            .Select(s=>Keys.TryGetValue(s,out var key)?key:(ushort)char.ToUpperInvariant(s[0])).ToArray();
        return codes.Concat(codes.Reverse()).Select((vk,i)=>new Stroke(vk,0,(vk is >=33 and <=40 or 46?1u:0u)|(i<codes.Length?0u:2u)))
            .ToArray();
    }
    /// <summary>The strokes that type a text as Unicode characters (down and up per UTF-16 unit).</summary>
    internal static Stroke[] Unicode(string text)=>text.SelectMany(c=>new[]{new Stroke(0,c,4),new Stroke(0,c,6)}).ToArray();
    [StructLayout(LayoutKind.Sequential)] struct Keyboard {public ushort Key,Scan;public uint Flags,Time;public nuint Extra;}
    [StructLayout(LayoutKind.Sequential)] struct Mouse {public int X,Y;public uint Data,Flags,Time;public nuint Extra;}
    [StructLayout(LayoutKind.Explicit)] struct Payload{[FieldOffset(0)]public Keyboard K;[FieldOffset(0)]public Mouse M;}
    [StructLayout(LayoutKind.Sequential)] struct Input{public uint Type;public Payload Payload;}
    [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,Input[] data,int size);
    // Each key event is one 40-byte INPUT passed to SendInput.
    // Page Up through the arrows and Delete share scan codes with the keypad. Without the extended flag, Num Lock makes Windows release
    // Shift around them.
    static readonly HashSet<int> Extended=[33,34,35,36,37,38,39,40,46,0xAD,0xAE,0xAF,0xB0,0xB1,0xB3];
    /// <summary>
    /// The tests' recording user32 (extended keys): receives each INPUT buffer instead of Windows (null in real use).
    /// </summary>
    internal static Func<byte[],uint>? Recorder;
    [DllImport("user32.dll",EntryPoint="SendInput")] static extern uint SendRaw(uint count,byte[] input,int size);
    static void Key(int code,bool down,bool unicode=false){
        var b=new byte[40];
        BitConverter.TryWriteBytes(b.AsSpan(0),1u);
        BitConverter.TryWriteBytes(b.AsSpan(unicode?10:8),(ushort)code);
        BitConverter.TryWriteBytes(b.AsSpan(12),(unicode?4u:Extended.Contains(code)?1u:0u)|(down?0u:2u));
        if((Recorder?.Invoke(b)??SendRaw(1,b,40))==0)throw new InvalidOperationException("Windows blocked input to this window.");
    }
    static readonly Dictionary<string,int> Codes=BuildCodes();
    static Dictionary<string,int> BuildCodes(){
        var keys=new Dictionary<string,int>{
            ["enter"]=13,["tab"]=9,["space"]=32,["escape"]=27,["backspace"]=8,["delete"]=46,
            ["left"]=37,["right"]=39,["down"]=40,["up"]=38,["home"]=36,["end"]=35,["pageup"]=33,["pagedown"]=34,
            ["primary"]=17,["ctrl"]=17,["shift"]=16,["alt"]=18,["meta"]=91,
            ["-"]=189,["="]=187,[","]=188,["."]=190,["/"]=191,["["]=219,["]"]=221};
        for(int i=0;i<26;i++)keys[((char)('a'+i)).ToString()]=65+i;
        for(int i=0;i<10;i++)keys[i.ToString(System.Globalization.CultureInfo.InvariantCulture)]=48+i;
        // VK_F1 (0x70) … VK_F12 (0x7B).
        for(int i=1;i<=12;i++)keys["f"+i]=0x6F+i;
        // VK_MEDIA_PLAY_PAUSE, VK_MEDIA_NEXT_TRACK, VK_MEDIA_PREV_TRACK and the volume keys.
        keys["playpause"]=0xB3;keys["nexttrack"]=0xB0;keys["prevtrack"]=0xB1;keys["volumeup"]=0xAF;keys["volumedown"]=0xAE;
        keys["volumemute"]=0xAD;
        return keys;
    }
    static readonly HashSet<string> Modifiers=["primary","meta","shift","ctrl","alt"];
    /// <summary>
    /// driver.press(value): modifiers go down in order, and every pressed key is released in reverse order even after a failure.
    /// </summary>
    internal static void Press(string value){
        var chord=value.ToLowerInvariant().Split('+').Select(Js.Trim).ToArray();
        if(chord.Length>5||chord.Select((k,i)=>!Codes.ContainsKey(k)||i<chord.Length-1&&!Modifiers.Contains(k)).Any(bad=>bad))
            throw new InvalidOperationException("Unsupported shortcut");
        var held=new List<string>();
        try{
            foreach(var k in chord){Key(Codes[k],true);held.Insert(0,k);}
        }finally{
            foreach(var k in held)Key(Codes[k],false);
        }
    }
    /// <summary>driver.type(value): one Unicode key down and up per UTF-16 unit.</summary>
    internal static void Type(string value){
        foreach(char c in value){Key(c,true,true);Key(c,false,true);}
    }
    /// <summary>
    /// Sends prepared strokes at once (the Alt tap that unlocks a foreground switch); never leaves a modifier held after a partial
    /// failure.
    /// </summary>
    internal static void Send(Stroke[] strokes){
        var events=strokes.Select(s=>new Input{Type=1,Payload=new Payload{K=new Keyboard{Key=s.Key,Scan=s.Scan,Flags=s.Flags}}}).ToArray();
        uint sent=SendInput((uint)events.Length,events,Marshal.SizeOf<Input>());
        if(sent!=events.Length){
            // Never leave a modifier held after a partial chord.
            var release=strokes.Take((int)sent).Where(s=>(s.Flags&2)==0&&s.Key!=0)
                .Select(s=>new Input{Type=1,Payload=new Payload{K=new Keyboard{Key=s.Key,Flags=(s.Flags&1)|2}}}).Reverse().ToArray();
            // Best effort: the chord already failed and the exception below says so, whatever this release returns.
            if(release.Length>0)_=SendInput((uint)release.Length,release,Marshal.SizeOf<Input>());
            throw new InvalidOperationException("O Windows não aceitou a entrada completa. Confira o aplicativo.");
        }
    }
}
