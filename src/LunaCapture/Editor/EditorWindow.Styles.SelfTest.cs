using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    // TestOutputs가 만드는 격리된 편집 창에서만 호출한다.
    void TestStyles()
    {
        static void Check(bool ok, string test)
        {
            if (!ok) throw new InvalidOperationException("Style test failed: " + test);
        }
        void Button(ItemKind kind)
        {
            var b = _toolbar.Items.First(i => i.Kind == kind).Bounds;
            OnMouseDown((b.Left+b.Right)/2,(b.Top+b.Bottom)/2);
        }
        void Slot(int id)
        {
            var r = StripRect();
            var b = StyleCell(id);
            int x = r.Left+(int)((b.X+b.Width/2)*StyleScale), y = r.Top+(int)((b.Y+b.Height/2)*StyleScale);
            Check(_stylesOpen && HitStrip(x,y) == id, "slot hit " + id);
            OnMouseDown(x,y);
        }
        void Click(int x, int y, bool shift = false) =>
            OnMouseDown(_imgX+(int)(x*_zoom), _imgY+(int)(y*_zoom), shift);

        var original = Presets;
        var clipboard = _copiedStyle;
        try
        {
            AppSettings.Current.ShapePresets = [];
            OnResize(1280, 720);
            SetTool(Tool.Objects);
            var source = (RectAnnotation)_items[0];
            source.FillColor = 0x4D2584C3;
            source.FontSize = 22;
            var a = new RectAnnotation { A = new(60,40), B = new(112,92), Color = 0xFF010101,
                Shape = ShapeKind.RoundedRect, Width = 3, FontSize = 14, Text = "원본" };
            a.SetTail(TailDir.BottomLeft, 1);
            var tail = a.Tail;
            var b = new RectAnnotation { A = new(155,90), B = new(201,136), Shape = ShapeKind.Ellipse,
                Color = 0xFF010101, Width = 5, FontSize = 13 };
            var line = new ArrowAnnotation { StartLink = new(a.ShapeId, Port.Right), EndLink = new(b.ShapeId, Port.Left),
                Route = LineRoute.Elbow, Width = 3, Color = 0xFF8754A2 };
            _items.AddRange([a,b,line]);
            RebuildCommitted();
            SetObjectSelection([source]);
            int count = _undo.Count;
            Button(ItemKind.Styles); Slot(4);
            var preset = ShapePreset.From(source);
            Check(Presets.SequenceEqual([preset]) && _undo.Count == count, "save");
            var read = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(AppSettings.FilePath), SettingsJson.Default.AppSettings);
            Check(read?.ShapePresets.Single() == preset, "persist");
            Button(ItemKind.Styles); Slot(5);
            Check(Presets.Count == 1 && !HasStrip, "deduplicate");
            Button(ItemKind.Styles); Slot(Manage);
            Check(_removeStyle && Presets.Count == 1, "delete mode");
            OnKeyDown(Win.VK_ESCAPE,false,false);
            Check(!HasStrip && Presets.Count == 1, "cancel delete");

            Button(ItemKind.Painter);
            Check(_paintingStyle && ShapeOrderBar() == null, "paint mode");
            Click(86,65,true);
            Check(_paintingStyle && ShapePreset.From(a) == preset && a.Text == "원본" && a.Tail == tail &&
                a.Shape == ShapeKind.RoundedRect && line.StartLink?.Shape == a.ShapeId, "paint hollow body");
            Click(178,112);
            Check(!_paintingStyle && ShapePreset.From(b) == preset && b.Shape == ShapeKind.Ellipse, "paint once");
            Button(ItemKind.Painter);
            OnKeyDown(Win.VK_ESCAPE,false,false);
            Check(!_paintingStyle && _selected == b && _undo.Count == count+2, "cancel painting");
            Undo(); Undo();

            SetObjectSelection([_items[0]]);
            OnKeyDown('C',true,false,alt:true);
            ((RectAnnotation)_items[0]).FillColor = 0;
            SetObjectSelection(_items.Skip(1));
            OnKeyDown('V',true,false,alt:true);
            var targets = _items.Skip(1).OfType<RectAnnotation>().ToList();
            Check(targets.All(t => ShapePreset.From(t) == preset) && _items[3].Color == line.Color &&
                _undo.Count == count+1 && SelectedObjects().Count == 3, "mixed selection and snapshot");
            OnKeyDown('V',true,false,alt:true);
            Check(_undo.Count == count+1, "no duplicate undo");
            Undo();
            Check(_items[1].Width == 3 && _items[2].Width == 5, "one undo");
            Redo();
            var restored = ObjectTransfer.Decode(ObjectTransfer.Encode(_items.Skip(1)));
            Check(restored[0] is RectAnnotation after && ShapePreset.From(after) == preset && after.Tail == tail &&
                ((ArrowAnnotation)restored[2]).StartLink?.Shape == after.ShapeId, "restore and links");

            SetObjectSelection(_items.Skip(1));
            Button(ItemKind.Styles); Slot(2);
            Check(((RectAnnotation)_items[1]).Stroke >> 24 == 0 && ((RectAnnotation)_items[2]).Interior >> 24 == 77 &&
                ((RectAnnotation)_items[1]).FontSize == 22, "built-in");
            SetTool(Tool.Rect);
            Button(ItemKind.Favorite);
            Check(ShapePreset.From(NewShape(new(0,0),new(20,20))) == preset, "new shape");
            Button(ItemKind.Styles); Slot(0);
            Check(DrawingWidth == 3 && DrawingFill >> 24 == 0, "outline");

            foreach (var (from,to) in new (Annotation,Annotation)[]
            {
                (new TextAnnotation { FontSize = 30, Color = 12 }, new TextAnnotation { Text = "abc" }),
                (new PenAnnotation { Width = 8, Color = 123 }, new PenAnnotation()),
                (new PenAnnotation { Width = 12, Color = 456, Highlighter = true }, new PenAnnotation { Highlighter = true }),
                (new NumberAnnotation { Glow = true, Square = true, FontSize = 12, Width = 2 }, new NumberAnnotation { Number = 7 }),
                (new ArrowAnnotation { Start = LineEnd.Dot, End = LineEnd.Square, Width = 4 }, line)
            })
            {
                var style = AnnotationStyle.Read(from)!;
                style.Apply(to);
                Check(AnnotationStyle.Read(to) == style && line.Route == LineRoute.Elbow && line.StartLink != null, "copy " + style.Kind);
            }
            Check(AnnotationStyle.Read(new MosaicAnnotation()) == null && AnnotationStyle.Read(new StickerAnnotation()) == null,
                "unsupported");
            for (int i = 1; i < ShapePreset.Limit; i++)
            {
                _shapeWidth = i+8;
                Button(ItemKind.Styles); Slot(4+i);
            }
            Check(Presets.Count == ShapePreset.Limit && Presets[0] == preset, "full list");
            Button(ItemKind.Styles); Slot(9);
            Check(DrawingWidth == 13, "last saved slot");
            Check(UpdatePresets([]) && Presets.Count == 0, "remove");
        }
        finally
        {
            _copiedStyle = clipboard;
            AppSettings.Current.ShapePresets = original;
            AppSettings.Save();
        }
    }
}
