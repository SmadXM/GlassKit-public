#include <windows.h>
#include <windowsx.h>
#include <dwmapi.h>
#include <d3d11_4.h>
#include <vector>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.System.h>
#include <winrt/Windows.UI.Composition.h>
#include <winrt/Windows.UI.Composition.Desktop.h>
#include <winrt/Windows.Graphics.DirectX.h>
#include <windows.ui.composition.interop.h>
#include <DispatcherQueue.h>
#include "Paint.h"
#pragma comment(lib, "advapi32")
#pragma comment(lib, "windowsapp")
#pragma comment(lib, "CoreMessaging")
#pragma comment(lib, "d3d11")
namespace ui = winrt::Windows::UI::Composition;
namespace abiUI = ABI::Windows::UI::Composition;
namespace dx = winrt::Windows::Graphics::DirectX;

#include <winrt/Windows.Foundation.Numerics.h>

#include <uiautomation.h>
#pragma comment(lib, "uiautomationcore")
using Callback = LRESULT (*)(HWND, UINT, WPARAM, LPARAM, float, int);
constexpr UINT Layout = WM_APP + 100, Paint = Layout + 1, ResetInput = Layout + 2;
constexpr UINT DeviceRemoved = WM_APP + 1010, ApplyDpi = WM_APP + 1011;

struct Panel
{
    Callback callback;
    HWND h{}, child{}, keyboardReturn{};
    DWORD keyboardPid{},keyboardThread{};
    RECT pendingBounds{};
    UINT pendingDpi{};
    void applyScale()
    {
        if (!pendingDpi || busy)
            return;
        auto bounds = pendingBounds;
        scale = pendingDpi / 96.f;
        pendingDpi = 0;
        if (GetCapture() == h)
            ReleaseCapture();
        refresh(true, &bounds);
    }
    bool forceSolid{}, test{}, ready{}, busy{}, fallback{}, lost{}, anchored = true, hosted{}, motion = true;
    POINT anchor{};
    HWND jump{};
    bool passive{};
    int kind{}; // 1 dock, 2 application card
    const wchar_t* className() const { return kind==1?L"GlassKit.Dock.Bar":kind==2?L"GlassKit.Dock.Card":kind==3?L"GlassKit.Dock.Widgets":kind==4?L"GlassKit.Dock.Tray":L"GlassKit023"; }
    const wchar_t* childName() const { return kind==1?L"GlassKit.Dock.Bar.SW":kind==2?L"GlassKit.Dock.Card.SW":kind==3?L"GlassKit.Dock.Widgets.SW":kind==4?L"GlassKit.Dock.Tray.SW":L"GlassKit023Software"; }
    unsigned shows{}, deactivated{}, hides{};
    RECT menuBounds{};
    bool menuVisible() const
    {
        RECT now{};
        return jump && GetForegroundWindow()==jump && IsWindowVisible(jump) &&
               GetWindowRect(jump,&now) && EqualRect(&now,&menuBounds);
    }
    void preferences(){
        auto flags=call(Layout+4);
        face.dock=kind==1||kind==3||kind==4;
        face.material=std::min(int((flags>>3)&3),2);
        HIGHCONTRAST hc{sizeof(hc)};
        face.contrast=SystemParametersInfo(SPI_GETHIGHCONTRAST,sizeof(hc),&hc,0)&&(hc.dwFlags&HCF_HIGHCONTRASTON);
        if(face.dock)face.radius=std::clamp(float((flags>>8)&255),20.f,30.f);
        forceSolid=(flags&1)!=0;
        motion=(flags&2)==0;
        face.dense=(flags&4)!=0;
    }
    int pad{}, w{}, height{};
    float scale = 1;
    Face face;
    // A dense Dock can render 29 app tiles plus departing icons and indicators.
    static constexpr int PaintCapacity = 384;
    Command items[PaintCapacity]{};
    winrt::Windows::System::DispatcherQueueController queue{nullptr};
    ui::Compositor c{nullptr};
    ui::Desktop::DesktopWindowTarget target{nullptr};
    ui::CompositionGraphicsDevice graphics{nullptr};
    ui::CompositionDrawingSurface surface{nullptr}, overlay{nullptr};
    ui::ContainerVisual root{nullptr};
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11Device4> monitored;
    winrt::handle removed;
    HANDLE wait{};
    DWORD cookie{};
    static void CALLBACK deviceLost(void *data, BOOLEAN)
    {
        PostMessage(static_cast<HWND>(data), DeviceRemoved, 0, 0);
    }
    com_ptr<ID2D1HwndRenderTarget> software;
    com_ptr<ID2D1Factory> factory;
    LRESULT call(UINT m, WPARAM a = 0, LPARAM b = 0)
    {
        return callback(h, m, a, b, scale, pad);
    }
    void detach()
    {
        face.discard();
        software = nullptr;
        if (child)
        {
            DestroyWindow(child);
            child = nullptr;
        }
        if (root)
            try
            {
                root.StopAnimation(L"Opacity");
            }
            catch (...)
            {
            }
        if (target)
            try
            {
                target.Root(nullptr);
                target.Close();
            }
            catch (...)
            {
            }
        root = nullptr;
        overlay = nullptr;
        surface = nullptr;
        target = nullptr;
    }
    void release()
    {
        if (wait)
        {
            UnregisterWaitEx(wait, INVALID_HANDLE_VALUE);
            wait = nullptr;
        }
        if (monitored)
        {
            monitored->UnregisterDeviceRemoved(cookie);
            monitored = nullptr;
        }
        removed.close();
        detach();
        graphics = nullptr;
        device = nullptr;
    }
    ~Panel()
    {
        release();
        if (c)
            try
            {
                c.Close();
            }
            catch (...)
            {
            }
        c = nullptr;
        if (queue)
            try
            {
                auto done = queue.ShutdownQueueAsync();
                MSG msg{};
                while (done.Status() == winrt::Windows::Foundation::AsyncStatus::Started)
                {
                    MsgWaitForMultipleObjectsEx(0, nullptr, 50, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
                    while (PeekMessage(&msg, nullptr, 0, 0, PM_REMOVE))
                        DispatchMessage(&msg);
                }
            }
            catch (...)
            {
            }
    }
    bool transparent()
    {
        HIGHCONTRAST hc{sizeof(hc)};
        DWORD enabled = 1, bytes = 4;
        RegGetValue(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
                    L"EnableTransparency", RRF_RT_REG_DWORD, nullptr, &enabled, &bytes);
        BOOL dwm{};
        return !forceSolid && enabled && !GetSystemMetrics(SM_REMOTESESSION) &&
               SystemParametersInfo(SPI_GETHIGHCONTRAST, sizeof(hc), &hc, 0) &&
               !(hc.dwFlags & HCF_HIGHCONTRASTON) && SUCCEEDED(DwmIsCompositionEnabled(&dwm)) && dwm;
    }
    void start()
    {
        if (!queue && !winrt::Windows::System::DispatcherQueue::GetForCurrentThread())
        {
            DispatcherQueueOptions options{sizeof(options), DQTYPE_THREAD_CURRENT, DQTAT_COM_STA};
            check_hresult(CreateDispatcherQueueController(
                options, reinterpret_cast<ABI::Windows::System::IDispatcherQueueController **>(
                             winrt::put_abi(queue))));
        }
        if (!c)
            c = ui::Compositor();
        BOOL yes = TRUE;
        check_hresult(DwmSetWindowAttribute(h, DWMWA_USE_HOSTBACKDROPBRUSH, &yes, sizeof yes));
        check_hresult(c.as<abiUI::Desktop::ICompositorDesktopInterop>()->CreateDesktopWindowTarget(
            h, true, reinterpret_cast<abiUI::Desktop::IDesktopWindowTarget **>(winrt::put_abi(target))));
        if (graphics)
            return;
        ++devices;
        check_hresult(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr,
                                        D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION,
                                        device.put(), nullptr, nullptr));
        auto d4 = device.as<ID3D11Device4>();
        removed.attach(CreateEvent(nullptr, TRUE, FALSE, nullptr));
        winrt::check_bool(removed.get());
        check_hresult(d4->RegisterDeviceRemovedEvent(removed.get(), &cookie));
        monitored = d4;
        winrt::check_bool(
            RegisterWaitForSingleObject(&wait, removed.get(), deviceLost, h, INFINITE, WT_EXECUTEONLYONCE));
        com_ptr<ID2D1Device> d2;
        check_hresult(D2D1CreateDevice(device.as<IDXGIDevice>().get(), nullptr, d2.put()));
        check_hresult(c.as<abiUI::ICompositorInterop>()->CreateGraphicsDevice(
            d2.get(), reinterpret_cast<abiUI::ICompositionGraphicsDevice **>(winrt::put_abi(graphics))));
    }
    template <class Fn> void update(ui::CompositionDrawingSurface const &dest, Fn fn)
    {
        auto io = dest.as<abiUI::ICompositionDrawingSurfaceInterop>();
        com_ptr<ID2D1DeviceContext> dc;
        POINT p{};
        check_hresult(io->BeginDraw(nullptr, __uuidof(ID2D1DeviceContext), dc.put_void(), &p));
        try
        {
            dc->SetDpi(96 * scale, 96 * scale);
            dc->SetTransform(Matrix3x2F::Translation(p.x / scale, p.y / scale));
            fn(dc.get());
        }
        catch (...)
        {
            io->EndDraw();
            throw;
        }
        check_hresult(io->EndDraw());
    }
    // Explicit test-only pixel probe of the actual GPU composition overlay.
    // Never capture the desktop, and never perform a GPU readback in normal operation.
    bool reviewCapture{};
    HRESULT reviewCaptureResult{E_FAIL};
    std::vector<uint32_t> reviewPixels;
    void reviewOverlay(ID2D1DeviceContext* dc)
    {
        reviewPixels.clear();
        reviewCaptureResult=E_FAIL;
        try {
            check_hresult(dc->Flush());
            D2D1_MATRIX_3X2_F t{};
            dc->GetTransform(&t);
            UINT x=UINT(roundf(t._31*scale)), y=UINT(roundf(t._32*scale));
            com_ptr<ID2D1Image> image;
            dc->GetTarget(image.put());
            auto bitmap=image.as<ID2D1Bitmap1>();
            com_ptr<IDXGISurface> surface;
            check_hresult(bitmap->GetSurface(surface.put()));
            com_ptr<ID3D11Texture2D> texture;
            UINT subresource{};
            check_hresult(surface.as<IDXGISurface2>()->GetResource(__uuidof(ID3D11Texture2D),texture.put_void(),&subresource));
            D3D11_TEXTURE2D_DESC desc{};
            texture->GetDesc(&desc);
            if(desc.Format!=DXGI_FORMAT_B8G8R8A8_UNORM || x+UINT(w)>desc.Width || y+UINT(height)>desc.Height)
                throw winrt::hresult_error(E_INVALIDARG);
            auto stagingDesc=desc;
            stagingDesc.Width=w; stagingDesc.Height=height;
            stagingDesc.ArraySize=1; stagingDesc.MipLevels=1; stagingDesc.BindFlags=0;
            stagingDesc.MiscFlags=0; stagingDesc.Usage=D3D11_USAGE_STAGING; stagingDesc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
            com_ptr<ID3D11Device> owner;
            texture->GetDevice(owner.put());
            com_ptr<ID3D11DeviceContext> context;
            owner->GetImmediateContext(context.put());
            com_ptr<ID3D11Texture2D> stage;
            check_hresult(owner->CreateTexture2D(&stagingDesc,nullptr,stage.put()));
            D3D11_BOX rect{x,y,0,x+UINT(w),y+UINT(height),1};
            context->CopySubresourceRegion(stage.get(),0,0,0,0,texture.get(),subresource,&rect);
            D3D11_MAPPED_SUBRESOURCE mapped{};
            reviewPixels.resize(size_t(w)*height);
            check_hresult(context->Map(stage.get(),0,D3D11_MAP_READ,0,&mapped));
            for(int row=0;row<height;++row)
                memcpy(reviewPixels.data()+size_t(row)*w,static_cast<byte*>(mapped.pData)+size_t(row)*mapped.RowPitch,size_t(w)*4);
            context->Unmap(stage.get(),0);
            reviewCaptureResult=S_OK;
        }catch(...){reviewPixels.clear();reviewCaptureResult=winrt::to_hresult();}
    }
    unsigned builds{}, frames{}, devices{};
    void build()
    {
        if (!target)
            start();
        auto make = [&](int extra=0) {
            return graphics.CreateDrawingSurface({float(w), float(height+extra)},
                                                 dx::DirectXPixelFormat::B8G8R8A8UIntNormalized,
                                                 dx::DirectXAlphaMode::Premultiplied);
        };
        ++builds;
        surface = make();
        auto mask = make();
        update(mask, [&](ID2D1DeviceContext *dc) {
            dc->Clear(ColorF(0u, 0.f));
            com_ptr<ID2D1SolidColorBrush> brush;
            check_hresult(dc->CreateSolidColorBrush(ColorF(0xffffff), brush.put()));
            dc->FillRoundedRectangle(RoundedRect(RectF(0, 0, face.W, face.H), face.radius, face.radius), brush.get());
        });
        root = c.CreateContainerVisual();
        root.Offset({float(pad), float(pad), 0});
        root.Size({float(w), float(height)});
        // Keep the host backdrop out of the shadow source (150% regression).
        auto caster = c.CreateSpriteVisual();
        caster.Size(root.Size());
        auto shadow = c.CreateDropShadow();
        shadow.Mask(c.CreateSurfaceBrush(mask));
        const auto look = SurfaceLook(face.material, face.light, face.dense);
        shadow.Offset({0, 5 * scale, 0});
        shadow.BlurRadius(look.shadowBlur * scale);
        shadow.Opacity(look.shadowOpacity);
        caster.Shadow(shadow);
        root.Children().InsertAtTop(caster);
        auto group = c.CreateContainerVisual();
        group.Size(root.Size());
        auto shape = c.CreateRoundedRectangleGeometry();
        shape.Size(root.Size());
        shape.CornerRadius({face.radius * scale, face.radius * scale});
        group.Clip(c.CreateGeometricClip(shape));
        root.Children().InsertAtTop(group);
        auto add = [&](ui::CompositionBrush const &brush) {
            auto sprite = c.CreateSpriteVisual();
            sprite.Size(root.Size());
            sprite.Brush(brush);
            group.Children().InsertAtTop(sprite);
        };
        add(c.CreateHostBackdropBrush());
        add(c.CreateSurfaceBrush(surface));
        // A separate drawing surface uses the existing shadow margin above the glass.
        if(kind==1){
            overlay=make(pad);
            auto icons=c.CreateSpriteVisual();
            icons.Size({float(w),float(height+pad)});
            icons.Offset({0,-float(pad),0});
            icons.Brush(c.CreateSurfaceBrush(overlay));
            root.Children().InsertAtTop(icons);
            update(surface,[&](auto dc){face.paint(dc,true,nullptr,0);});
        }
    }
    void position(RECT const *suggested = nullptr)
    {
        RECT r{};
        GetWindowRect(h, &r);
        if (suggested)
            r = *suggested;
        if(hosted&&anchored)r={anchor.x,anchor.y,anchor.x+1,anchor.y+1};
        MONITORINFO mi{sizeof(mi)};
        winrt::check_bool(GetMonitorInfo(MonitorFromRect(&r, MONITOR_DEFAULTTONEAREST), &mi));
        auto area = mi.rcWork;
        // A registered AppBar occupies the reserved band below rcWork.
        if(face.dock&&hosted&&anchor.y>area.bottom)area.bottom=mi.rcMonitor.bottom;
        int width = w + 2 * pad, total = height + 2 * pad;
        int x = anchored ? area.right - width : r.left, y = anchored ? area.bottom - total : r.top;
        if(hosted&&anchored){
            int gap=kind?0:int(roundf(7.f*scale));
            // The bottom 32-DIP composition margin otherwise covers the taskbar
            // button or the first row of the native flyout during hit testing.
            total = height + pad + std::min(pad, int(roundf((face.dock?10.f:6.f)*scale)));
            x=anchor.x-width/2;
            y=anchor.y-pad-height-gap;
            // Top menu invokes the existing sound inspector with a physical point below its
            // own reserved band, not an ordinary bottom tray or unrelated menu anchor.
            HWND menuBar=(!face.dock&&!jump&&!passive)?FindWindowW(nullptr,L"GlassKit · Menu Bar"):nullptr;
            RECT topBounds{};
            bool topMenu=menuBar&&IsWindowVisible(menuBar)&&GetPropW(menuBar,L"GlassKit.MenuBar.v1")==reinterpret_cast<HANDLE>(1)&&
                GetWindowRect(menuBar,&topBounds)&&anchor.x>=topBounds.left&&anchor.x<topBounds.right&&
                anchor.y>=topBounds.bottom&&anchor.y<=topBounds.bottom+int(16*scale);
            if(topMenu)y=anchor.y-pad+gap;
            else if(y+pad<area.top){
                if(jump||passive||anchor.y<area.bottom-32){
                    int side=jump?menuBounds.right:anchor.x+int(320*scale);
                    int left=jump?menuBounds.left:anchor.x-int(320*scale);
                    if(side+gap+w<=area.right)x=side+gap-pad;
                    else if(left-gap-w>=area.left)x=left-gap-width+pad;
                    else {PostMessage(h,WM_CLOSE,0,0);return;}
                    y=area.top-pad;
                }else y=anchor.y+gap-pad;
            }
        }
        x = std::clamp(x, int(area.left) - pad, std::max(int(area.left), int(area.right) - w) - pad);
        y = std::clamp(y, int(area.top) - pad, std::max(int(area.top), int(area.bottom) - height) - pad);
        winrt::check_bool(SetWindowPos(h, HWND_TOPMOST, x, y, width, total, SWP_NOACTIVATE));
    }
    void animate()
    {
        BOOL motion = TRUE;
        SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, &motion, 0);
        if (!root || !motion || !this->motion)
            return;
        auto fade = c.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, .84f);
        fade.InsertKeyFrame(1, 1);
        fade.Duration(std::chrono::milliseconds(160));
        root.StartAnimation(L"Opacity", fade);
    }
    void draw()
    {
        ++frames;
        int count = int(call(Paint, PaintCapacity, reinterpret_cast<LPARAM>(items)));
        if (count < 0 || count > PaintCapacity)
            throw winrt::hresult_invalid_argument();
        if (lost)
        {
            lost = false;
            throw winrt::hresult_error(DXGI_ERROR_DEVICE_REMOVED);
        }
        if (software)
        {
            software->BeginDraw();
            try
            {
                face.paint(software.get(), false, items, count);
            }
            catch (...)
            {
                software->EndDraw();
                throw;
            }
            check_hresult(software->EndDraw());
        }
        else
        {
            check_hresult(device->GetDeviceRemovedReason());
            if(kind==1){
                update(overlay,[&](auto dc){
                    D2D1_MATRIX_3X2_F transform{};
                    dc->GetTransform(&transform);
                    transform._32+=pad/scale;
                    dc->SetTransform(transform);
                    face.paint(dc,true,items,count,true);
                    if(test&&reviewCapture)reviewOverlay(dc);
                });
            }else update(surface, [&](auto dc) { face.paint(dc, true, items, count); });
        }
    }
    void refresh(bool rebuild = false, RECT const *suggested = nullptr)
    {
        if (busy || !ready)
            return;
        busy = true;
        auto layout = call(Layout);
        float newHeight = float(layout & 65535);
        face.light = (layout & 65536) != 0;
        float newWidth = float(layout >> 17);
        if (newWidth < 64 || newHeight < (face.dock?48:64))
        {
            busy = false;
            PostQuitMessage(4);
            return;
        }
        bool resize = face.H != newHeight || face.W != newWidth;
        face.W = newWidth;
        face.H = newHeight;
        if(face.dock)face.radius=std::min(face.radius,newHeight*.5f);
        w = int(ceilf(face.W * scale));
        height = int(ceilf(face.H * scale));
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (rebuild || resize || attempt)
                {
                    fallback = attempt == 2 || !transparent();
                    face.solid = fallback;
                    pad = fallback ? 0 : int(roundf(32 * scale));
                    if (!fallback && child)
                        detach();
                    if (fallback)
                    {
                        detach();
                        child = CreateWindowEx(WS_EX_LAYERED, childName(), L"",
                                               WS_CHILD | WS_VISIBLE | WS_DISABLED, 0, 0, w, height, h,
                                               nullptr, GetModuleHandle(nullptr), nullptr);
                        winrt::check_bool(child);
                        winrt::check_bool(SetLayeredWindowAttributes(child, 0, 255, LWA_ALPHA));

                        if (!factory)
                            check_hresult(
                                D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, factory.put()));
                        check_hresult(factory->CreateHwndRenderTarget(
                            RenderTargetProperties(D2D1_RENDER_TARGET_TYPE_SOFTWARE, PixelFormat(),
                                                   96 * scale, 96 * scale),
                            HwndRenderTargetProperties(child, SizeU(w, height)), software.put()));
                    }
                    else
                        build();
                    position(suggested);
                    int d = int(face.radius * 2 * scale);
                    auto region = fallback ? CreateRoundRectRgn(0, 0, w + 1, height + 1, d, d) : nullptr;
                    if (!SetWindowRgn(h, region, TRUE) && region)
                        DeleteObject(region);
                }
                draw();
                if (target && (rebuild || resize || attempt))
                {
                    target.Root(root);
                    if (resize && kind!=1)
                        animate();
                }
                busy = false;
                if (pendingDpi)
                    PostMessage(h, ApplyDpi, 0, 0);
                return;
            }
            catch (...)
            {
                release();
            }
        }
        busy = false;
        PostQuitMessage(3);
    }
    // Explorer may retain the foreground after a taskbar gesture. Only reserve
    // Escape while this transient panel is visible without keyboard focus.
    bool escapeRegistered{};
    void releaseEscape()
    {
        if (escapeRegistered)
            UnregisterHotKey(h, 3);
        escapeRegistered = false;
    }
    int slideFrom{}, slideTo{};
    ULONGLONG slideStart{};
    bool slideHides{};
    void slideFrame()
    {
        float t=std::min(1.f,float(GetTickCount64()-slideStart)/160.f);
        float remaining=1-t;
        RECT r{};
        GetWindowRect(h,&r);
        SetWindowPos(h,nullptr,r.left,slideTo+int((slideFrom-slideTo)*remaining*remaining*remaining),
                     0,0,SWP_NOSIZE|SWP_NOACTIVATE|SWP_NOZORDER);
        if(t>=1){
            KillTimer(h,10);
            if(slideHides)hide();
        }
    }
    void startSlide(bool down)
    {
        RECT r{};
        GetWindowRect(h,&r);
        MONITORINFO screen{sizeof(screen)};
        GetMonitorInfo(MonitorFromWindow(h,MONITOR_DEFAULTTONEAREST),&screen);
        slideHides=down;
        slideFrom=down?r.top:screen.rcMonitor.bottom;
        slideTo=down?screen.rcMonitor.bottom:r.top;
        slideStart=GetTickCount64();
        slideFrame();
        if(!SetTimer(h,10,15,nullptr)){
            slideStart-=160;
            slideFrame();
        }
    }
    void keyboardFocus(HWND expected)
    {
        if(!h||!IsWindowVisible(h)||kind==0||kind>2||!expected||
            GetForegroundWindow()!=expected)return;
        if(expected!=h){
            DWORD pid{};
            const DWORD thread=GetWindowThreadProcessId(expected,&pid);
            // Respect the current foreground owner and Windows focus rules.
            // No AttachThreadInput, simulated keys, or global shortcut.
            if(!thread||!SetForegroundWindow(h)||GetForegroundWindow()!=h)return;
            keyboardReturn=expected; keyboardThread=thread; keyboardPid=pid;
        }
        if(GetForegroundWindow()==h)SetFocus(h);
    }
    void returnKeyboard()
    {
        if(!h||GetForegroundWindow()!=h||!keyboardReturn||!IsWindowVisible(keyboardReturn))return;
        DWORD pid{};
        if(GetWindowThreadProcessId(keyboardReturn,&pid)!=keyboardThread||pid!=keyboardPid)return;
        const HWND restore=keyboardReturn;
        keyboardReturn=nullptr;
        SetForegroundWindow(restore);
    }
    void hide()
    {
        KillTimer(h,10);
        if (GetCapture() == h)
            ReleaseCapture();
        KillTimer(h, 1);
        releaseEscape();
        KillTimer(h,3);
        jump=nullptr;keyboardReturn=nullptr;passive=false;++hides;
        call(ResetInput);
        if (root)
            root.StopAnimation(L"Opacity");
        ShowWindow(h, SW_HIDE);
    }
    void show(bool slide=false)
    {
        if (IsWindowVisible(h))
            return;
        if (device && FAILED(device->GetDeviceRemovedReason()))
            release();
        if ((!software && !surface) || fallback == transparent())
            refresh(true);
        else
        {
            position();
            refresh();
        }
        animate();
        if(slide&&motion)startSlide(false);
        ShowWindow(h, (jump||passive)?SW_SHOWNOACTIVATE:SW_SHOW);
        if (!IsWindowVisible(h))
            ShowWindow(h, (jump||passive)?SW_SHOWNOACTIVATE:SW_SHOW);
        UpdateWindow(h);
    }

    LRESULT message(UINT m, WPARAM a, LPARAM b)
    {
        if (!ready)
            return DefWindowProc(h, m, a, b);
        if (test)
            switch (m)
            {
            case WM_APP + 1:
                show();
                return 1;
            case WM_APP + 2:
                hide();
                return 1;
            case WM_APP + 5:
                if (a >= 96 && a <= 384)
                {
                    RECT r{};
                    GetWindowRect(h, &r);
                    SendMessage(h, WM_DPICHANGED, MAKELONG(a, a), LPARAM(&r));
                }
                return w;
            case WM_APP + 6:
                lost = true;
                refresh();
                return surface ? 1 : 0;
            case WM_APP + 7:
                forceSolid = a != 0;
                refresh(true);
                return fallback;
            case WM_APP + 8:
                return pad;
            case WM_APP + 9:
                if (!IsWindowVisible(h))
                    release();
                return 1;
            case WM_APP + 21: return shows;
            case WM_APP + 22: return deactivated;
            case WM_APP + 23: return hides;
            case WM_APP + 24:
                if(kind!=1||!overlay||fallback||busy)return E_NOTIMPL;
                reviewCapture=true; refresh(); reviewCapture=false;
                return reviewCaptureResult;
            case WM_APP + 25:
                if(a<UINT(w)&&b>=0&&b<height&&reviewPixels.size()==size_t(w)*height)
                    return reviewPixels[size_t(b)*w+a];
                return -1;
            case WM_APP + 11: return frames;
            case WM_APP + 12: return builds;
            case WM_APP + 13: return devices;
            case WM_APP + 14: return face.conversions;
            case WM_APP + 15: return call(Layout + 5);
            case WM_APP + 16: return call(Layout + 6);
            case WM_APP + 17: return call(Layout + 7);
            case WM_APP + 10:
                return int(roundf(96 * scale));
            }
        switch (m)
        {
        case DeviceRemoved:
            if (!busy && device && FAILED(device->GetDeviceRemovedReason()))
            {
                release();
                if (IsWindowVisible(h))
                    refresh(true);
            }
            return 0;
        case WM_DPICHANGED:
            if (!HIWORD(a) || !b)
                return 0;
            // SetWindowPos and system broadcasts can re-enter while a surface is being rebuilt.
            // Copy the borrowed RECT before returning. Publish scale and geometry together.
            pendingDpi = HIWORD(a);
            pendingBounds = *reinterpret_cast<RECT const *>(b);
            applyScale();
            return 0;
        case ApplyDpi:
            applyScale();
            return 0;
        case WM_SETTINGCHANGE:
        case WM_DWMCOMPOSITIONCHANGED:
        case WM_DISPLAYCHANGE:
            if (!busy)
            {
                call(Layout + 3);
                preferences(); // Keep native system background in sync with refreshed managed text.
                if (IsWindowVisible(h))
                {
                    if (m == WM_DWMCOMPOSITIONCHANGED)
                        detach();
                    if (m != WM_SETTINGCHANGE || fallback == transparent())
                        refresh(true);
                    else
                        refresh();
                }
            }
            return 0;
        case WM_EXITSIZEMOVE:
            anchored = false;
            position();
            return 0;
        case WM_NCHITTEST: {
            POINT p{GET_X_LPARAM(b), GET_Y_LPARAM(b)};
            ScreenToClient(h, &p);
            float x = (p.x - pad) / scale, y = (p.y - pad) / scale;
            if(kind==1&&y<0&&call(Layout+9,0,MAKELPARAM(p.x,p.y))==1)return HTCLIENT;
            float dx = x - std::clamp(x, face.radius, face.W - face.radius), dy = y - std::clamp(y, face.radius, face.H - face.radius);
            return dx * dx + dy * dy > face.radius*face.radius ? HTTRANSPARENT : HTCLIENT;
        }
        case WM_ERASEBKGND:
            return 1;
        case WM_PAINT: {
            PAINTSTRUCT ps{};
            BeginPaint(h, &ps);
            EndPaint(h, &ps);
            if (!busy && IsWindowVisible(h) &&
                (software || (device && FAILED(device->GetDeviceRemovedReason()))))
                refresh();
            return 0;
        }
        case WM_CLOSE:
            if(hosted){hide();return 0;}
            PostQuitMessage(0);
            return 0;
        case WM_MOUSEACTIVATE:
            if(kind==1&&HIWORD(b)==WM_LBUTTONDOWN)call(WM_MOUSEACTIVATE,a,b);
            if(jump||face.dock||(kind==2&&passive))return MA_NOACTIVATE;
            passive=false;
            break;
        case WM_TIMER:
            if(face.dock&&a==10){slideFrame();return 0;}
            if(face.dock&&a==9){KillTimer(h,9);hide();return 0;}
            if(a==3){if(jump&&!menuVisible())hide();return 0;}
            break;
        case WM_HOTKEY:
            if (hosted && escapeRegistered && a == 3)
                return SendMessage(h, WM_KEYDOWN, VK_ESCAPE, 0);
            break;
        case WM_ACTIVATE:
            if (hosted && LOWORD(a) != WA_INACTIVE)
                releaseEscape();
            if(!face.dock && hosted && LOWORD(a)==WA_INACTIVE && IsWindowVisible(h)&&!jump&&!passive){++deactivated;hide();}
            break;
        case WM_GETOBJECT:
            if (LONG(b) == -25)
                return call(m, a, b);
            break;
        case WM_MOUSEWHEEL: {
            POINT pt{GET_X_LPARAM(b), GET_Y_LPARAM(b)};
            ScreenToClient(h, &pt);
            b = MAKELPARAM(pt.x, pt.y);
            break;
        }
        case WM_MOUSEMOVE: {
            TRACKMOUSEEVENT t{sizeof(t), TME_LEAVE, h, 0};
            TrackMouseEvent(&t);
            break;
        }
        }
        if (!busy && (m == WM_TIMER || m == WM_MOUSELEAVE || m == WM_CAPTURECHANGED || m == WM_KILLFOCUS ||
                      m == WM_SETFOCUS || m == WM_KEYDOWN || m == WM_KEYUP || m == WM_LBUTTONDOWN ||
                      m == WM_LBUTTONUP || (kind && m==WM_RBUTTONUP) || (kind==1&&(m==WM_MBUTTONDOWN||m==WM_MBUTTONUP)) ||
                      m == WM_MOUSEMOVE || m == WM_MOUSEWHEEL ||
                      (test && m == WM_APP + 3) || m == WM_APP + 20))
        {
            auto action = call(m, a, b);
            switch (action)
            {
            case 0:
                return 0;
            case 1:
                refresh();
                return 1;
            case 2:
                if(kind==2&&m==WM_KEYDOWN&&a==VK_ESCAPE)returnKeyboard();
                hide();
                return 1;
            case 3:
                if(jump||kind)return 0;
                anchored = false;
                return SendMessage(h, WM_NCLBUTTONDOWN, HTCAPTION, GetMessagePos());
            case 4:
                PostQuitMessage(4);
                return 0;
            }
        }
        return DefWindowProc(h, m, a, b);
    }
    static LRESULT CALLBACK childProc(HWND child, UINT m, WPARAM a, LPARAM b)
    {
        if (m == WM_NCHITTEST)
            return HTTRANSPARENT;
        if (m == WM_PAINT)
        {
            ValidateRect(child, nullptr);
            InvalidateRect(GetParent(child), nullptr, FALSE);
            return 0;
        }
        return DefWindowProc(child, m, a, b);
    }
    static LRESULT CALLBACK proc(HWND h, UINT m, WPARAM a, LPARAM b) noexcept
    {
        auto p = reinterpret_cast<Panel *>(GetWindowLongPtr(h, GWLP_USERDATA));
        if (m == WM_NCCREATE)
        {
            p = static_cast<Panel *>(reinterpret_cast<CREATESTRUCT *>(b)->lpCreateParams);
            p->h = h;
            SetWindowLongPtr(h, GWLP_USERDATA, LONG_PTR(p));
        }
        try
        {
            return p ? p->message(m, a, b) : DefWindowProc(h, m, a, b);
        }
        catch (...)
        {
            PostQuitMessage(5);
            return 0;
        }
    }
    void create()
    {
        POINT pt{};
        GetCursorPos(&pt);
        if(hosted)pt=anchor;
        if (test && !hosted) pt = {1468, 470};
        anchored = hosted || !test;
        winrt::check_bool(CreateWindowEx(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOREDIRECTIONBITMAP,
                                         className(), kind?L"Glass Dock":hosted?L"Glass Audio":L"Glass Audio Demo", WS_POPUP, pt.x, pt.y, 1, 1,
                                         nullptr, nullptr, GetModuleHandle(nullptr), this));
        scale = GetDpiForWindow(h) / 96.f;
        ready = true;
    }
};
extern "C" __declspec(dllexport) int RunPanel(Callback callback, int flags, int commandSize) noexcept
{
    if (!callback || commandSize != sizeof(Command))
        return 1;
    auto instance = GetModuleHandle(nullptr);
    WNDCLASS wc{};
    wc.lpfnWndProc = Panel::proc;
    int surface=flags>>4;
    wc.lpszClassName = surface==1?L"GlassKit.Dock.Bar":surface==2?L"GlassKit.Dock.Card":surface==3?L"GlassKit.Dock.Widgets":surface==4?L"GlassKit.Dock.Tray":L"GlassKit023";
    wc.hInstance = instance;
    wc.hCursor = LoadCursor(nullptr, IDC_ARROW);
    if (!RegisterClass(&wc))
        return 2;
    WNDCLASS sw = wc;
    sw.lpfnWndProc = Panel::childProc;
    sw.lpszClassName = surface==1?L"GlassKit.Dock.Bar.SW":surface==2?L"GlassKit.Dock.Card.SW":surface==3?L"GlassKit.Dock.Widgets.SW":surface==4?L"GlassKit.Dock.Tray.SW":L"GlassKit023Software";
    if (!RegisterClass(&sw))
    {
        UnregisterClass(wc.lpszClassName, instance);
        return 2;
    }
    int result = 0;
    {
        Panel panel{callback};
        panel.forceSolid = flags & 1;
        panel.test = flags & 2;
        panel.kind=flags>>4; panel.hosted=flags&8;
        bool toggle = !panel.test && !panel.hosted && RegisterHotKey(nullptr, 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'G');
        bool quit = !panel.test && !panel.hosted && RegisterHotKey(nullptr, 2, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'Q');
        try
        {
            if (!toggle && !panel.test && !panel.hosted && (flags & 4))
                throw winrt::hresult_error(HRESULT_FROM_WIN32(ERROR_HOTKEY_ALREADY_REGISTERED));
            if ((flags & 4) == 0)
            {
                panel.create();
                panel.show();
            }
            MSG msg{};
            int status;
            while ((status = GetMessage(&msg, nullptr, 0, 0)) > 0)
            {
                if(panel.hosted&&!msg.hwnd&&msg.message==WM_APP+50){
                    if(panel.face.dock&&panel.h){
                        if(msg.wParam==10){
                            if(IsWindowVisible(panel.h)){
                                if(panel.motion)panel.startSlide(true);else panel.hide();
                            }
                            continue;
                        }
                        if(msg.wParam==6 && KillTimer(panel.h,9) && panel.root){
                            panel.root.StopAnimation(L"Opacity");
                            panel.root.Opacity(1.f);
                        }
                        if(msg.wParam==8&&panel.root&&panel.motion&&IsWindowVisible(panel.h)){
                            auto fade=panel.c.CreateScalarKeyFrameAnimation();
                            fade.InsertKeyFrame(1,0);
                            fade.Duration(std::chrono::milliseconds(120));
                            panel.root.StartAnimation(L"Opacity",fade);
                            if(!SetTimer(panel.h,9,120,nullptr))panel.hide();
                            continue;
                        }
                    }
                    if(msg.wParam==12){panel.keyboardFocus(reinterpret_cast<HWND>(msg.lParam));continue;}
                    if(msg.wParam==13&&panel.kind==1){panel.returnKeyboard();continue;}
                    if(msg.wParam==7){
                        if(panel.h&&IsWindowVisible(panel.h)&&!panel.jump){
                            panel.anchor={LONG(msg.lParam),LONG(msg.lParam>>32)};
                            panel.position();
                        }
                        continue;
                    }
                    if(msg.wParam==1||msg.wParam==5||msg.wParam==6||msg.wParam==11){
                        ++panel.shows;
                        panel.passive=msg.wParam==6||msg.wParam==11;
                        panel.anchor={LONG(msg.lParam),LONG(msg.lParam>>32)};
                        panel.jump=msg.wParam==5?reinterpret_cast<HWND>(msg.lParam):nullptr;
                        if(panel.jump){
                            if(!GetWindowRect(panel.jump,&panel.menuBounds)||!panel.menuVisible()){
                                if(panel.h)panel.hide();else panel.call(ResetInput);
                                continue;
                            }
                            auto& r=panel.menuBounds;
                            panel.anchor={(r.left+r.right)/2,r.top+MulDiv(12,GetDpiForWindow(panel.jump),96)};
                        }else if(panel.test&&msg.wParam==1)panel.anchor={500,600};
                        panel.anchored=true;
                        panel.preferences();
                        if(!panel.h)panel.create();
                        else {
                            if(MonitorFromWindow(panel.h,MONITOR_DEFAULTTONEAREST)!=MonitorFromPoint(panel.anchor,MONITOR_DEFAULTTONEAREST))
                                SetWindowPos(panel.h,nullptr,panel.anchor.x,panel.anchor.y,0,0,SWP_NOSIZE|SWP_NOACTIVATE|SWP_NOZORDER);
                            panel.scale=GetDpiForWindow(panel.h)/96.f;
                        }
                        KillTimer(panel.h,10);
                        if(IsWindowVisible(panel.h)){
                            panel.refresh();panel.position();
                        }else panel.show(msg.wParam==11);
                        if(panel.kind==2)panel.call(Layout+8);
                        if(panel.jump){
                            panel.releaseEscape();
                            if(!panel.menuVisible()||!SetTimer(panel.h,3,25,nullptr))panel.hide();
                            continue;
                        }
                        KillTimer(panel.h,3);
                        if(panel.passive){
                            panel.releaseEscape();
                            continue;
                        }
                        SetForegroundWindow(panel.h);
                        if (panel.kind==0&&GetForegroundWindow()!=panel.h&&!panel.escapeRegistered)
                            panel.escapeRegistered=RegisterHotKey(panel.h,3,MOD_NOREPEAT,VK_ESCAPE)!=FALSE;
                    }else if(panel.h&&IsWindowVisible(panel.h)){
                        if(msg.wParam==2||msg.wParam==8)panel.hide();
                        else if(msg.wParam==3)panel.refresh();
                        else if(msg.wParam==4){panel.preferences();panel.refresh(true);}
                    }
                    continue;
                }
                if ((msg.message == WM_HOTKEY && !panel.hosted) || (panel.test && !msg.hwnd && msg.message == WM_APP + 1))
                {
                    if (msg.wParam == 2)
                        break;
                    if (!panel.h)
                        panel.create();
                    if (IsWindowVisible(panel.h))
                        panel.hide();
                    else
                        panel.show();
                }
                else
                {
                    TranslateMessage(&msg);
                    DispatchMessage(&msg);
                }
                if (!toggle && !panel.test && !panel.hosted && panel.h && !IsWindowVisible(panel.h))
                    break;
            }
            result = status < 0 ? 6 : msg.message == WM_QUIT ? int(msg.wParam) : 0;
        }
        catch (...)
        {
            result = int(winrt::to_hresult());
        }
        if (toggle)
            UnregisterHotKey(nullptr, 1);
        if (quit)
            UnregisterHotKey(nullptr, 2);
        if (panel.h)
        {
            panel.releaseEscape();
            KillTimer(panel.h,3);
            KillTimer(panel.h,2);
            KillTimer(panel.h,3);
            panel.ready = false;
            KillTimer(panel.h, 1);
            panel.release();
            UiaReturnRawElementProvider(panel.h, 0, 0, nullptr);
            DestroyWindow(panel.h);
        }
    }
    UnregisterClass(sw.lpszClassName, instance);
    UnregisterClass(wc.lpszClassName, instance);
    return result;
}

// Test-only bitmap of the production D2D surface. This deliberately does not
// create an HWND, DWM target, global hotkey or desktop-capture session.
extern "C" __declspec(dllexport) int ReviewPanelPng(wchar_t const* path,
    Command const* items, int count, int commandSize, int width, int height, int radius, int dpi, int flags) noexcept
{
    if (!path || !items || commandSize != sizeof(Command) || count < 0 || count > int(Panel::PaintCapacity) ||
        width < 64 || width > 2048 || height < 40 || height > 2048 || radius < 0 ||
        radius > std::min(width, height) / 2 || dpi < 96 || dpi > 288)
        return E_INVALIDARG;
    const HRESULT init = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (FAILED(init) && init != RPC_E_CHANGED_MODE) return init;
    struct Apartment { bool owns; ~Apartment(){if(owns)CoUninitialize();} } apartment{SUCCEEDED(init)};
    try
    {
        com_ptr<IWICImagingFactory> wic;
        check_hresult(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(wic.put())));
        const auto pixels = SizeU(UINT((width * dpi + 95) / 96), UINT((height * dpi + 95) / 96));
        com_ptr<IWICBitmap> bitmap;
        check_hresult(wic->CreateBitmap(pixels.width, pixels.height, GUID_WICPixelFormat32bppPBGRA,
                                       WICBitmapCacheOnLoad, bitmap.put()));
        com_ptr<ID2D1Factory> factory;
        check_hresult(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, factory.put()));
        com_ptr<ID2D1RenderTarget> rt;
        check_hresult(factory->CreateWicBitmapRenderTarget(bitmap.get(),
            RenderTargetProperties(D2D1_RENDER_TARGET_TYPE_SOFTWARE,
                PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_PREMULTIPLIED), float(dpi), float(dpi)), rt.put()));
        Face face;
        face.W = float(width); face.H = float(height); face.radius = float(radius);
        face.light = (flags & 1) != 0; face.solid = (flags & 2) != 0; face.dense = (flags & 4) != 0;
        face.material = (flags >> 3) & 3;
        rt->BeginDraw();
        face.paint(rt.get(), true, items, count, false, true);
        check_hresult(rt->EndDraw());

        com_ptr<IWICStream> stream;
        check_hresult(wic->CreateStream(stream.put()));
        check_hresult(stream->InitializeFromFilename(path, GENERIC_WRITE));
        com_ptr<IWICBitmapEncoder> encoder;
        check_hresult(wic->CreateEncoder(GUID_ContainerFormatPng, nullptr, encoder.put()));
        check_hresult(encoder->Initialize(stream.get(), WICBitmapEncoderNoCache));
        com_ptr<IWICBitmapFrameEncode> frame;
        check_hresult(encoder->CreateNewFrame(frame.put(), nullptr));
        check_hresult(frame->Initialize(nullptr));
        check_hresult(frame->SetSize(pixels.width, pixels.height));
        check_hresult(frame->SetResolution(double(dpi), double(dpi)));
        WICPixelFormatGUID format = GUID_WICPixelFormat32bppBGRA;
        check_hresult(frame->SetPixelFormat(&format));
        com_ptr<IWICFormatConverter> convert;
        check_hresult(wic->CreateFormatConverter(convert.put()));
        check_hresult(convert->Initialize(bitmap.get(), format, WICBitmapDitherTypeNone, nullptr, 0,
                                          WICBitmapPaletteTypeCustom));
        check_hresult(frame->WriteSource(convert.get(), nullptr));
        check_hresult(frame->Commit());
        check_hresult(encoder->Commit());
        return 0;
    }
    catch (...) { return int(winrt::to_hresult()); }
}
