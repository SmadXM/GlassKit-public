#pragma once
#include <d2d1_1.h>
#include <dwrite.h>
#include <wincodec.h>
#pragma comment(lib,"windowscodecs")
#pragma comment(lib,"ole32")
#include <cmath>
#include <algorithm>
#pragma comment(lib, "d2d1")
#pragma comment(lib, "dwrite")

using namespace D2D1;
using winrt::check_hresult;
using winrt::com_ptr;

struct Command
{
    int kind;
    float x, y, w, h, r;
    unsigned color;
    float opacity;
    wchar_t text[64];
};
static_assert(sizeof(Command) == 160);

// Pearl / Twilight: one neutral film over the compositor-owned backdrop;
// the functional layer remains opaque ink. Match the shared WPF shell tones.
struct SurfaceRecipe
{
    unsigned tint;
    float opacity, edgeGlint, shadowBlur, shadowOpacity;
};
constexpr SurfaceRecipe SurfaceLook(int material, bool light, bool dense)
{
    if (material == 1) return {light ? 0xf0eff0u : 0x2b292du,
        dense ? (light ? .86f : .87f) : (light ? .80f : .81f), light ? .37f : .27f, 20.f, .18f};
    if (material == 2) return {light ? 0xdfdde0u : 0x252427u,
        dense ? (light ? .94f : .95f) : (light ? .91f : .92f), light ? .24f : .18f, 18.f, .21f};
    return {light ? 0xf6f4f5u : 0x242226u,
        dense ? (light ? .72f : .74f) : (light ? .63f : .67f), light ? .58f : .43f, 24.f, .20f};
}
static_assert(SurfaceLook(0, true, false).opacity < SurfaceLook(1, true, false).opacity &&
              SurfaceLook(1, true, false).opacity < SurfaceLook(2, true, false).opacity);
static_assert(SurfaceLook(0, false, false).opacity < SurfaceLook(0, false, true).opacity);

struct Face
{
    float W = 332, H = 182, radius = 23;
    bool light = false, solid = false, dense = true, dock = false, contrast = false;
    int material = 0; // 0 Liquid, 1 Frosted, 2 Graphite; low preference bits, separate from geometry.
    com_ptr<IWICImagingFactory> imaging;
    unsigned conversions{};
    struct Tile { unsigned serial{}; com_ptr<ID2D1Bitmap> bitmap; };
    Tile tiles[40]{};
    unsigned slot{};
    com_ptr<ID2D1SolidColorBrush> brush;
    void discard()
    {
        for(auto& tile:tiles)tile={};
        slot=0;
        brush=nullptr;
    }
    void icon(ID2D1RenderTarget* rt,Command const& a){
        if(!imaging && FAILED(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(imaging.put()))))return;
        const auto bounds=RectF(a.x,a.y,a.x+a.w,a.y+a.h);
        for(auto const& tile:tiles)
            if(a.color && tile.serial==a.color && tile.bitmap){
                rt->DrawBitmap(tile.bitmap.get(),bounds);
                return;
            }
        ++conversions;
        com_ptr<IWICBitmap> source;
        com_ptr<IWICFormatConverter> convert;
        com_ptr<ID2D1Bitmap> bitmap;
        HICON handle{};
        memcpy(&handle,a.text,sizeof handle);
        if(SUCCEEDED(imaging->CreateBitmapFromHICON(handle,source.put()))&&
           SUCCEEDED(imaging->CreateFormatConverter(convert.put()))&&
           SUCCEEDED(convert->Initialize(source.get(),GUID_WICPixelFormat32bppPBGRA,WICBitmapDitherTypeNone,nullptr,0,WICBitmapPaletteTypeCustom))&&
           SUCCEEDED(rt->CreateBitmapFromWicBitmap(convert.get(),bitmap.put())))
        {
            rt->DrawBitmap(bitmap.get(),bounds);
            if(a.color)tiles[slot++%40]={a.color,std::move(bitmap)};
        }
    }
    com_ptr<IDWriteFactory> write;
    com_ptr<IDWriteTextFormat> title, caption, value, device, centerValue, centerCaption;
    void init()
    {
        check_hresult(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory),
                                          reinterpret_cast<IUnknown **>(write.put_void())));
        auto format = [&](auto &font, float size, DWRITE_FONT_WEIGHT weight) {
            check_hresult(write->CreateTextFormat(L"Segoe UI Variable Text", nullptr, weight,
                                                  DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, size,
                                                  L"ru-RU", font.put()));
            font->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
            font->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
            com_ptr<IDWriteInlineObject> ellipsis;
            DWRITE_TRIMMING trim{DWRITE_TRIMMING_GRANULARITY_CHARACTER,0,0};
            if(SUCCEEDED(write->CreateEllipsisTrimmingSign(font.get(),ellipsis.put())))font->SetTrimming(&trim,ellipsis.get());
        };
        format(title, 16, DWRITE_FONT_WEIGHT_SEMI_BOLD);
        format(caption, 12, DWRITE_FONT_WEIGHT_NORMAL);
        format(value, 16, DWRITE_FONT_WEIGHT_SEMI_BOLD);
        format(device, 13, DWRITE_FONT_WEIGHT_MEDIUM);
        value->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_TRAILING);
        format(centerValue, 16, DWRITE_FONT_WEIGHT_SEMI_BOLD);
        format(centerCaption, 12, DWRITE_FONT_WEIGHT_NORMAL);
        centerValue->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_CENTER);
        centerCaption->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_CENTER);
    }
    void paint(ID2D1RenderTarget *rt, bool clipped, Command const *items, int count,
               bool foreground=false, bool bounded=false)
    {
        if (!write)
            init();

        const auto look = SurfaceLook(material, light, dense);
        unsigned tint = look.tint;
        if(contrast){
            auto c=GetSysColor(COLOR_WINDOW); tint=(GetRValue(c)<<16)|(GetGValue(c)<<8)|GetBValue(c);
        }
        const float density = solid ? 1.f : look.opacity;
        if(foreground || bounded)rt->Clear(ColorF(0u,0.f));
        else rt->Clear(ColorF(tint,density));
        rt->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);

        if(!brush)check_hresult(rt->CreateSolidColorBrush(ColorF(0u), brush.put()));
        auto ink = [&](unsigned c, float a = 1.f) {
            brush->SetColor(ColorF(c, a));
            return brush.get();
        };
        auto rect = [&](float x, float y, float w, float h, float r, ID2D1Brush *b) {
            rt->FillRoundedRectangle(RoundedRect(RectF(x, y, x + w, y + h), r, r), b);
        };
        auto gradient = [&](std::initializer_list<D2D1_GRADIENT_STOP> colors, auto a, auto b) {
            com_ptr<ID2D1GradientStopCollection> stops;
            check_hresult(rt->CreateGradientStopCollection(colors.begin(), (UINT)colors.size(), stops.put()));
            com_ptr<ID2D1LinearGradientBrush> g;
            check_hresult(
                rt->CreateLinearGradientBrush(LinearGradientBrushProperties(a, b), stops.get(), g.put()));
            return g;
        };
        // A bounded layer is used by the PNG review only; the live compositor
        // already clips the rectangular D2D drawing surface to this silhouette.
        if (bounded && !foreground)
            rect(0, 0, W, H, radius, ink(tint, density));
        if (clipped && !foreground && !solid)
        {
            float dpiX{}, dpiY{};
            rt->GetDpi(&dpiX, &dpiY);
            const float line = 96.f / std::max(96.f, dpiX);
            const float inset = line * .5f;
            const float corner = std::max(0.f, radius - inset);
            // One perimeter, not a second border: a short specular lobe draws
            // the upper edge; the rest is a quiet neutral outline. No bloom
            // or diagonal color wash across the face or the content.
            const unsigned edgeColor = light ? 0x3f3b43u : 0xe7e3e6u;
            auto edge = gradient(
                {{0.f, ColorF(0xffffffu, look.edgeGlint)},
                 {.17f, ColorF(0xffffffu, look.edgeGlint * .57f)},
                 {.35f, ColorF(edgeColor, .18f)},
                 {.79f, ColorF(edgeColor, .21f)},
                 {1.f, ColorF(edgeColor, .27f)}},
                Point2F(W * .13f, 0), Point2F(W * .89f, H));
            rt->DrawRoundedRectangle(RoundedRect(RectF(inset, inset, W - inset, H - inset), corner, corner),
                                     edge.get(), line);
        }
        auto label = [&](const wchar_t *s, auto &font, float x, float y, float w, float h, unsigned color) {
            rt->DrawText(s, (UINT)wcsnlen(s, 64), font.get(), RectF(x, y, x + w, y + h), ink(color),
                         D2D1_DRAW_TEXT_OPTIONS_CLIP);
        };

        for (int i = 0; i < count; i++)
        {
            auto &a = items[i];
            auto b = ink(a.color, a.opacity);
            auto box = RoundedRect(RectF(a.x, a.y, a.x + a.w, a.y + a.h), a.r, a.r);
            switch (a.kind)
            {
            case 0:
                rt->FillRoundedRectangle(box, b);
                break;
            case 1:
                rt->DrawRoundedRectangle(box, b, 1.5f);
                break;
            case 2:
                rt->DrawLine(Point2F(a.x, a.y), Point2F(a.w, a.h), b, a.r);
                for (auto p : {Point2F(a.x, a.y), Point2F(a.w, a.h)})
                    rt->FillEllipse(Ellipse(p, a.r / 2, a.r / 2), b);
                break;
            case 3: {
                auto tile = gradient({{0, ColorF(0xffaa73)}, {1, ColorF(0xc52446)}}, Point2F(a.x + 8, a.y),
                                     Point2F(a.x + 24, a.y + a.h));
                rt->FillRoundedRectangle(box, tile.get());
                break;
            }
            case 8: icon(rt,a);break;
            case 9: rt->PushAxisAlignedClip(box.rect,D2D1_ANTIALIAS_MODE_ALIASED); break;
            case 10: rt->PopAxisAlignedClip();break;
            default:
                label(a.text,
                      a.kind == 4   ? title
                      : a.kind == 5 ? caption
                      : a.kind == 6 ? value
                      : a.kind == 11 ? centerValue
                      : a.kind == 12 ? centerCaption
                                     : device,
                      a.x, a.y, a.w, a.h, a.color);
            }
        }
    }
};
