using GlassKit.Rendering.Interop;
using static GlassKit.Design.Tokens;
using Microsoft.Win32;

sealed class AudioPanel : Panel
{
    const int Theme = 0, Mute = 1, Expand = 2, Speaker = 3, Volume = 4, Output = 5, Mic = 6, Input = 7, First = 10;
    readonly string[] outputs = ["Наушники USB", "Динамики", "Монитор HDMI"];
    readonly string[] inputs = ["Микрофон USB", "Гарнитура", "Встроенный микрофон"];
    int volume = 65, output, input, menu = -1;
    bool muted, expanded, mic = true, system;
    Control[] controls = [];
    protected override int Height => expanded ? 258 : 182;
    protected override Control[] Controls => controls;
    string[] Options => menu == Output ? outputs : inputs;
    int MenuY => menu == Output ? 18 : 94;

    void Layout()
    {
        List<Control> list = [
            new(Theme,Role.IconButton,"Сменить тему",new(Padding,18,34,34)),
            new(Mute,Role.Toggle,"Без звука",new(251,19,Compact,Compact),true,muted?1:0),
            new(Expand,Role.Button,expanded?"Свернуть":"Развернуть",new(284,19,Compact,Compact)),
            new(Speaker,Role.IconButton,muted?"Включить звук":"Выключить звук",new(11,66,Compact,Compact)),
            new(Volume,Role.Slider,"Громкость",new(47,66,216,Compact),true,volume),
            new(Output,Role.Dropdown,outputs[output],new(Padding,126,300,Selector),true,menu==Output?1:0)];
        if (expanded)
        {
            list.Add(new(Mic, Role.Toggle, "Микрофон", new(280, 170, 36, 32), true, mic ? 1 : 0));
            list.Add(new(Input, Role.Dropdown, inputs[input], new(Padding, 202, 300, Selector), mic, menu == Input ? 1 : 0));
        }
        if (menu >= 0)
        {
            list.RemoveAll(c => c.Id != menu);
            for (int i = 0; i < Options.Length; i++) list.Add(new(First + i, Role.Option, Options[i], new(20, MenuY + 4 + i * 32, 292, 32)));
        }
        controls = list.ToArray();
    }
    protected override bool Dismiss()
    {
        if (menu < 0) return false;
        Focus = menu; menu = -1; Layout(); return true;
    }
    protected override void Activate(int id)
    {
        ClearInteraction();
        if (id >= First && menu >= 0)
        {
            if (menu == Output) output = id - First; else input = id - First;
            Dismiss(); return;
        }
        switch (id)
        {
            case Theme: system = false; Light = !Light; break;
            case Speaker: case Mute: muted = !muted; break;
            case Expand: expanded = !expanded; if (!expanded && Focus is Mic or Input) Focus = Expand; break;
            case Mic: mic = !mic; if (!mic && Focus == Input) Focus = Mic; break;
            case Output:
            case Input:
                if (menu == id) { Dismiss(); return; }
                menu = id; Focus = First + (id == Output ? output : input); break;
        }
        Layout();
    }
    protected override void Change(int id, int value)
    {
        if (id == Volume && volume != value) { volume = value; Layout(); }
    }
    protected override bool Shortcut(int key)
    {
        if (menu >= 0)
        {
            if (key == 27) { Dismiss(); return true; }
            if (key is 38 or 40)
            {
                Focus = First + (Math.Max(0, Focus - First) + (key == 38 ? 2 : 1)) % 3;
                return true;
            }
            return false;
        }
        int id = key switch { 113 => Expand, 84 => Theme, 77 => Mute, _ => -1 };
        if (id < 0) return false;
        Activate(id); return true;
    }
    protected override void Paint(ref Canvas c)
    {
        uint text = Light ? 0x182230u : 0xf8faffu, sub = Light ? 0x263645u : 0xeff5ffu,
          accent = Light ? 0x1464afu : 0x89c9ffu, inset = Light ? 0x072140u : 0xffffffu;
        if (menu != Output)
        {
            c.Add(Shape.Gradient, new(16, 18, 34, 34), 10, 0);
            ReadOnlySpan<int> bars = [2, 6, 10, 4, 7];
            for (int i = 0; i < 5; i++) c.Line(24 + i * 4.5f, 35 - bars[i], 24 + i * 4.5f, 35 + bars[i], 0xffffff, 1.7f);
            c.Label("Resonance", new(62, 16, 180, 21), text, Font.Title);
            if (Tip < 0 || menu >= 0) c.Label(muted ? "Звук выключен" : "Воспроизводится", new(62, 37, 180, 17), sub);
            Sound(ref c, 267, 35, !muted, text);
            Sound(ref c, 27, 82, muted, text);
            Chevron(ref c, 300, 35, expanded, sub);
            float x = 55 + volume * 2;
            c.Add(Shape.Fill, new(53, 79.5f, 204, 5), 2.5f, Light ? 0x112a43u : 0xe0ebffu, Light ? .212f : .26f);
            c.Add(Shape.Fill, new(53, 79.5f, x - 51, 5), 2.5f, accent, muted ? .45f : 1);
            bool drag = Pressed == Volume, over = Hover == Volume;
            float r = drag ? 6 : over ? 8 : 7;
            if (drag || over) Dot(ref c, x, 82, drag ? 14 : 12, accent, drag ? .38f : .2f);
            Dot(ref c, x, 82, r + .5f, accent); Dot(ref c, x, 82, r - .5f, 0xf8ffff); Dot(ref c, x, 82, drag ? 4 : 2.5f, accent);
            c.Label($"{volume}%", new(264, 66, 52, 32), text, Font.Value);
        }
        for (int row = 0; row < (expanded ? 2 : 1); row++)
        {
            float y = 146 + 76 * row;
            bool top = row == 0;
            if (top && menu == Input) continue;
            uint ink = top || mic ? text : Light ? 0x687883u : 0xa0abb8u;
            if (menu != (top ? Output : Input)) c.Label(top ? "Воспроизведение" : "Микрофон", new(16, y - 40, 240, 16), sub);
            c.Add(Shape.Fill, new(16, y - 20, 300, 40), ButtonRadius, inset, Light ? .063f : .094f);
            c.Label(top ? outputs[output] : inputs[input], new(54, y - 20, 220, 40), ink, Font.Device);
            Chevron(ref c, 297, y, menu == (top ? Output : Input), ink);
            if (top)
            {
                for (int i = 0; i < 20; i++)
                {
                    float a = i * .15708f, b = a + .15708f;
                    c.Line(39 - 7 * MathF.Cos(a), y - 7 * MathF.Sin(a), 39 - 7 * MathF.Cos(b), y - 7 * MathF.Sin(b), text);
                }
                c.Add(Shape.Outline, new(32, y, 3, 6), 1, text); c.Add(Shape.Outline, new(43, y, 3, 6), 1, text);
            }
            else
            {
                c.Add(Shape.Outline, new(36, y - 8, 6, 11), 3, ink);
                for (int i = 0; i < 16; i++)
                {
                    float a = i * MathF.PI / 16, b = a + MathF.PI / 16;
                    c.Line(39 - 7 * MathF.Cos(a), y + 7 * MathF.Sin(a), 39 - 7 * MathF.Cos(b), y + 7 * MathF.Sin(b), ink);
                }
                c.Line(39, y + 7, 39, y + 10, ink);
                if (menu != Input)
                {
                    c.Add(Shape.Fill, new(284, 178, 30, 16), 8, mic ? accent : sub, mic ? 1 : .4f);
                    Dot(ref c, mic ? 306 : 292, 186, 6, mic && !Light ? 0x182230u : 0xffffffu);
                }
            }
        }
        if (menu >= 0)
        {
            c.Add(Shape.Fill, new(16, MenuY, 300, 104), MenuRadius, Light ? 0xf5f8fcu : 0x252e39u);
            for (int i = 0; i < 3; i++)
            {
                float y = MenuY + 4 + i * 32;
                if (i == (menu == Output ? output : input)) Dot(ref c, 36, y + 16, 3, accent);
                c.Label(Options[i], new(52, y, 240, 32), text, Font.Device);
            }
        }
        foreach (var item in controls)
        {
            var box = item.Bounds;
            if (item.Id == Focus) c.Add(Shape.Outline, box, SmallRadius, accent);
            if (item.Role != Role.Slider && (item.Id == Hover || item.Id == Pressed))
                c.Add(Shape.Fill, box, SmallRadius, inset, item.Id == Pressed ? .19f : .09f);
            if (item.Id == Tip && menu < 0)
            {
                // Use the status slot so a hint never covers the slider or its value.
                float width = Math.Clamp(item.Name.Length * 8 + 20, 92, 188);
                c.Add(Shape.Fill, new(56, 38, width, 22), SmallRadius, Light ? 0xf5f8fcu : 0x252e39u);
                c.Label(item.Name, new(63, 38, width - 12, 22), text);
            }
        }
    }
    static void Chevron(ref Canvas c, float x, float y, bool up, uint ink)
    {
        int dy = up ? -2 : 2;
        c.Line(x - 4, y - dy, x, y + dy, ink); c.Line(x, y + dy, x + 4, y - dy, ink);
    }
    static void Dot(ref Canvas c, float x, float y, float r, uint ink, float opacity = 1) => c.Add(Shape.Fill, new(x - r, y - r, 2 * r, 2 * r), r, ink, opacity);
    static void Sound(ref Canvas c, float x, float y, bool cross, uint ink)
    {
        ReadOnlySpan<int> points = [0, -6, -4, -2, -7, -2, -7, 2, -4, 2, 0, 6, 0, -6];
        for (int i = 2; i < points.Length; i += 2) c.Line(x + points[i - 2], y + points[i - 1], x + points[i], y + points[i + 1], ink);
        if (cross) { c.Line(x + 3, y - 2, x + 7, y + 2, ink); c.Line(x + 3, y + 2, x + 7, y - 2, ink); }
        else for (int r = 4; r <= 7; r += 3) for (int i = -4; i < 4; i++)
        {
            float a = i * .19f, b = a + .19f;
            c.Line(x + r * MathF.Cos(a), y + r * MathF.Sin(a), x + r * MathF.Cos(b), y + r * MathF.Sin(b), ink, 1.35f);
        }
    }
    protected override void SettingsChanged()
    {
        if (system) Light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is 1;
    }
    [STAThread]
    static int Main(string[] args)
    {
        bool test = args.Contains("--test");
        AudioPanel p = new() { expanded = args.Contains("--expanded"), system = !args.Contains("--light") && !args.Contains("--dark") };
        p.Light = args.Contains("--light"); p.SettingsChanged();
        p.Layout();
        return p.Run(args.Contains("--solid"), test, args.Contains("--hidden"));
    }
}