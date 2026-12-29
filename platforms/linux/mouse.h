// Included in servertry.c after the native preferences row helpers.
#include "../link/link.h"
#include <X11/extensions/XTest.h>
#include <stdlib.h>

static AdwPreferencesGroup *mouse_group;
static AdwActionRow *share_status, *placement;
static GtkWidget *toggle_mouse, *accept_mouse, *enter_mouse;
static GtkDropDown *side_picker;
static GHashTable *devices;
static gboolean sending, receiving, xtest, entered, tracking, edge_ready;
static GtkWindow *pad;
static int px, py, edge, wheel, held, home_x, home_y, dwell;
static const int buttons[]={1,3,2};
static double last_x,last_y;
static guint poll_id;
static gint64 last_poll;
static void lock_changed(GDBusConnection *bus,const char *sender,const char *path,
        const char *iface,const char *signal,GVariant *params,gpointer data){
    gboolean locked=FALSE;
    if(g_variant_is_of_type(params,G_VARIANT_TYPE("(b)")))g_variant_get(params,"(b)",&locked);
    if(locked && poll_id)stop_mouse();
}
static void monitor_lock(void){
    GDBusConnection *bus=g_application_get_dbus_connection(G_APPLICATION(app));
    if(!bus)return;
    const char *services[]={"org.gnome.ScreenSaver","org.freedesktop.ScreenSaver"};
    for(unsigned i=0;i<G_N_ELEMENTS(services);i++)
        g_dbus_connection_signal_subscribe(bus,NULL,services[i],"ActiveChanged",NULL,NULL,
            G_DBUS_SIGNAL_FLAGS_NONE,lock_changed,NULL,NULL);
}

static void release_mouse(void) {
    if (entered && xtest) {
        for (int i=0;i<3;i++) if(held&(1<<i)) XTestFakeButtonEvent(xdisplay,buttons[i],False,0);
        XFlush(xdisplay);
    }
    entered=FALSE; held=wheel=0;
}
static void receive_frame(int k,int a,int b) {
    if(!receiving || !xtest) return;
    int screen=DefaultScreen(xdisplay);
    int w=DisplayWidth(xdisplay,screen)-1,h=DisplayHeight(xdisplay,screen)-1;
    if(k==1) {
        release_mouse(); entered=TRUE; edge=a;
        px=a<2?(a==0?w-12:12):(int)(w*(b/65535.0));
        py=a>=2?(a==2?h-12:12):(int)(h*(b/65535.0));
        XTestFakeMotionEvent(xdisplay,screen,px,py,0);
    } else if (!entered) return;
    else if(k==2) {
        px=CLAMP(px+a,0,w); py=CLAMP(py+b,0,h);
        XTestFakeMotionEvent(xdisplay,screen,px,py,0);
        if(!held && ((edge==0&&px==w&&a>0)||(edge==1&&!px&&a<0)||
           (edge==2&&py==h&&b>0)||(edge==3&&!py&&b<0))) {
            release_mouse(); STFrame(7,0,0);
        }
    } else if(k==3 && a>=0 && a<3 && !!(held&(1<<a))!=b) {
        held^=1<<a; XTestFakeButtonEvent(xdisplay,buttons[a],b,0);
    } else if(k==4) {
        wheel+=a;
        while(abs(wheel)>=120) {
            int btn=wheel>0?4:5; wheel+=wheel>0?-120:120;
            XTestFakeButtonEvent(xdisplay,btn,True,0);
            XTestFakeButtonEvent(xdisplay,btn,False,0);
        }
    } else if(k==6) release_mouse();
    XFlush(xdisplay);
}
static void warp(int x,int y) {
    XWarpPointer(xdisplay,None,DefaultRootWindow(xdisplay),0,0,0,0,x,y);
    XFlush(xdisplay);
}
static void mouse_home(void) {
    if(!pad)return;
    GtkWindow *old=pad; pad=NULL; tracking=FALSE; dwell=0; edge_ready=FALSE;
    gtk_window_destroy(old);
    if(xdisplay)warp(home_x,home_y);
    STFrame(6,0,0);
}
static gboolean pad_close(GtkWindow *w,gpointer data){mouse_home();return TRUE;}
static void focus_change(GtkWindow *w,GParamSpec *spec,gpointer data){
    if(w==pad && !gtk_window_is_active(w))mouse_home();
}
static gboolean pad_key(GtkEventControllerKey *c,guint key,guint code,GdkModifierType state,gpointer data){
    if(key==GDK_KEY_Escape)mouse_home();
    if(key==GDK_KEY_F12)stop_mouse();
    return TRUE;
}
static void pad_click(GtkGestureClick *c,int n,double x,double y,gpointer data){
    guint b=gtk_gesture_single_get_current_button(GTK_GESTURE_SINGLE(c));
    if(pad && b>=1 && b<=3)STFrame(3,b==1?0:b==3?1:2,GPOINTER_TO_INT(data));
}
static gboolean pad_scroll(GtkEventControllerScroll *c,double dx,double dy,gpointer data){
    if(pad)STFrame(4,CLAMP((int)(-dy*120),-2400,2400),0);
    return TRUE;
}
static void pad_move(GtkEventControllerMotion *c,double x,double y,gpointer data){
    if(tracking && pad)STFrame(2,CLAMP((int)(x-last_x)*2,-4096,4096),CLAMP((int)(y-last_y)*2,-4096,4096));
    tracking=TRUE;last_x=x;last_y=y;
}
static void pad_leave(void){ tracking=FALSE; }
static gboolean point(int *x,int *y,unsigned int *mask){
    Window root,child;int wx,wy;
    return XQueryPointer(xdisplay,DefaultRootWindow(xdisplay),&root,&child,x,y,&wx,&wy,mask);
}
static void start_pad(int pos) {
    if(!sending||pad)return;
    unsigned int mask;
    if(xdisplay&&!point(&home_x,&home_y,&mask))return;
    pad=GTK_WINDOW(gtk_window_new());
    gtk_window_set_application(pad,app);
    gtk_window_set_title(pad,"servertry · 鼠标共享");
    gtk_window_set_default_size(pad,640,420);
    GtkWidget *body=gtk_label_new(xdisplay?"正在控制对方鼠标\nEsc 返回本机    ·    F12 断开":
        "在窗口内移动、点击或滚动\n移出再移入可重新定位\nEsc 返回本机    ·    F12 断开");
    gtk_label_set_justify(GTK_LABEL(body),GTK_JUSTIFY_CENTER);
    gtk_window_set_child(pad,body);
    g_signal_connect(pad,"close-request",G_CALLBACK(pad_close),NULL);
    g_signal_connect(pad,"notify::is-active",G_CALLBACK(focus_change),NULL);
    GtkEventController *keys=gtk_event_controller_key_new();
    g_signal_connect(keys,"key-pressed",G_CALLBACK(pad_key),NULL);
    gtk_widget_add_controller(GTK_WIDGET(pad),keys);
    GtkGesture *click=gtk_gesture_click_new();
    gtk_gesture_single_set_button(GTK_GESTURE_SINGLE(click),0);
    g_signal_connect(click,"pressed",G_CALLBACK(pad_click),GINT_TO_POINTER(1));
    g_signal_connect(click,"released",G_CALLBACK(pad_click),GINT_TO_POINTER(0));
    gtk_widget_add_controller(body,GTK_EVENT_CONTROLLER(click));
    GtkEventController *scroll=gtk_event_controller_scroll_new(GTK_EVENT_CONTROLLER_SCROLL_VERTICAL|GTK_EVENT_CONTROLLER_SCROLL_DISCRETE);
    g_signal_connect(scroll,"scroll",G_CALLBACK(pad_scroll),NULL);
    gtk_widget_add_controller(body,scroll);
    if(xdisplay) {
        gtk_widget_set_cursor_from_name(body,"none");
        gtk_window_fullscreen(pad);
        GdkMonitor *m=gdk_display_get_monitor_at_surface(gdk_display_get_default(),gtk_native_get_surface(GTK_NATIVE(panel)));
        if(m) {
            GdkRectangle r;gdk_monitor_get_geometry(m,&r);
            int scale=gdk_monitor_get_scale_factor(m);
            px=(r.x+r.width/2)*scale;py=(r.y+r.height/2)*scale;
            gtk_window_fullscreen_on_monitor(pad,m);
        } else { px=DisplayWidth(xdisplay,DefaultScreen(xdisplay))/2; py=DisplayHeight(xdisplay,DefaultScreen(xdisplay))/2; }
        warp(px,py);
    } else {
        GtkEventController *motion=gtk_event_controller_motion_new();
        g_signal_connect(motion,"motion",G_CALLBACK(pad_move),NULL);
        g_signal_connect_swapped(motion,"leave",G_CALLBACK(pad_leave),NULL);
        gtk_widget_add_controller(body,motion);
    }
    gtk_window_present(pad);
    STFrame(1,gtk_drop_down_get_selected(side_picker),pos);
}
static void watch_pointer(void){
    int x,y;unsigned int mask;
    if(!xdisplay||!sending||!point(&x,&y,&mask))return;
    if(pad){
        if(gtk_window_is_active(pad)&&(x!=px||y!=py)){
            STFrame(2,CLAMP(x-px,-4096,4096),CLAMP(y-py,-4096,4096));warp(px,py);
        }
        return;
    }
    int w=DisplayWidth(xdisplay,DefaultScreen(xdisplay))-1,h=DisplayHeight(xdisplay,DefaultScreen(xdisplay))-1;
    int side=gtk_drop_down_get_selected(side_picker);
    gboolean at[]={x==0,x==w,y==0,y==h};
    if(!at[side]){dwell=0;edge_ready=TRUE;return;}
    if(mask&(Button1Mask|Button2Mask|Button3Mask)){dwell=0;return;}
    if(edge_ready && ++dwell>=25)start_pad((int)(65535.0*(side<2?(double)y/h:(double)x/w)));
}
static void remove_device(gpointer key,gpointer value,gpointer data){
    adw_preferences_group_remove(mouse_group,GTK_WIDGET(value));
}
static void clear_devices(void){
    g_hash_table_foreach(devices,remove_device,NULL);
    g_hash_table_remove_all(devices);
}
static void end_mouse(void){
    if(poll_id){g_source_remove(poll_id);poll_id=0;}
    mouse_home();release_mouse();STStop();
    sending=receiving=edge_ready=FALSE;dwell=0;rearm();
}
static void stop_mouse(void){
    if(!poll_id)return;
    end_mouse();clear_devices();update_status();
    gtk_widget_hide(accept_mouse);gtk_widget_hide(GTK_WIDGET(placement));
    gtk_button_set_label(GTK_BUTTON(toggle_mouse),"发现设备");
    adw_action_row_set_subtitle(share_status,"已停止共享");
}
static void connect_device(GtkButton *btn,gpointer data){
    if(STConnect(g_object_get_data(G_OBJECT(btn),"ip"),g_object_get_data(G_OBJECT(btn),"pin")))
        adw_action_row_set_subtitle(share_status,"正在连接…");
}
static gboolean poll_mouse(gpointer data){
    gint64 now=g_get_real_time();
    if(now-last_poll>8*G_USEC_PER_SEC){stop_mouse();return G_SOURCE_REMOVE;}
    last_poll=now;
    for(int i=0;i<128;i++){
        g_autofree char *raw=STNext();if(!raw)break;
        g_auto(GStrv) f=g_strsplit(raw,"|",-1);
        g_autofree char *msg=NULL;
        if(!strcmp(f[0],"scan"))msg=g_strdup_printf("%s · 请在另一台电脑打开共享",f[1]);
        if(!strcmp(f[0],"peer")||!strcmp(f[0],"gone")){
            GtkWidget *old=g_hash_table_lookup(devices,f[1]);
            if(old){adw_preferences_group_remove(mouse_group,old);g_hash_table_remove(devices,f[1]);}
            if(!strcmp(f[0],"peer")){
                AdwActionRow *r=row(mouse_group,f[2],DISPLAY);
                adw_action_row_set_subtitle(r,f[1]);
                GtkWidget *btn=gtk_button_new_with_label("连接");
                g_object_set_data_full(G_OBJECT(btn),"ip",g_strdup(f[1]),g_free);
                g_object_set_data_full(G_OBJECT(btn),"pin",g_strdup(f[3]),g_free);
                g_signal_connect(btn,"clicked",G_CALLBACK(connect_device),NULL);
                suffix(r,btn);g_hash_table_insert(devices,g_strdup(f[1]),r);
            }
        }
        if(!strcmp(f[0],"verify")){
            clear_devices();
            gboolean incoming=!strcmp(f[1],"receive");
            if(incoming&&!xtest){
                stop_mouse();adw_action_row_set_subtitle(share_status,"接收控制需要 X11 与 XTEST。当前可主动连接其他电脑。");
                return G_SOURCE_REMOVE;
            }
            msg=g_strdup_printf("%s %s\n请核对两端标识  %s",f[2],incoming?"请求控制本机鼠标":"等待对方确认",f[3]);
            gtk_widget_set_visible(accept_mouse,incoming);
        }
        if(!strcmp(f[0],"ready")){
            sending=!strcmp(f[1],"send");receiving=!sending;
            gtk_widget_set_visible(GTK_WIDGET(placement),sending);
            msg=g_strdup_printf("%s %s",f[2],sending?(xdisplay?"· 在所选边缘稍停即可跨屏":"· 点击进入后在窗口内移动"):"正在控制本机鼠标");
        }
        if(!strcmp(f[0],"frame")){
            if(sending)mouse_home();
            else receive_frame(atoi(f[1]),atoi(f[2]),atoi(f[3]));
        }
        if(!strcmp(f[0],"end")){
            gboolean active=sending||receiving;
            stop_mouse();adw_action_row_set_subtitle(share_status,active?"连接已结束":"连接未完成，请检查网络、确认超时或端口占用。");
            return G_SOURCE_REMOVE;
        }
        if(msg)adw_action_row_set_subtitle(share_status,msg);
    }
    watch_pointer();
    return G_SOURCE_CONTINUE;
}
static void toggle_discovery(void){
    if(poll_id){stop_mouse();return;}
    last_poll=g_get_real_time();
    STStart();poll_id=g_timeout_add(12,poll_mouse,NULL);update_status();
    gtk_button_set_label(GTK_BUTTON(toggle_mouse),"停止");
    adw_action_row_set_subtitle(share_status,"正在查找附近的电脑…");
}
static void approve_mouse(void){
    if(xtest&&gtk_widget_get_visible(accept_mouse)){gtk_widget_hide(accept_mouse);STAllow();}
}
static void enter_remote(void){start_pad(32768);}
static void mouse_controls(void){
    int ev,err,major,minor;
    xtest=xdisplay&&XTestQueryExtension(xdisplay,&ev,&err,&major,&minor);
    devices=g_hash_table_new_full(g_str_hash,g_str_equal,g_free,NULL);
    mouse_group=group_new("鼠标共享");
    share_status=row(mouse_group,"局域网设备",DISPLAY);
    adw_action_row_set_subtitle(share_status,xtest?"同一局域网 · 每次连接都需对方确认":"当前会话仅支持主动连接");
    toggle_mouse=gtk_button_new_with_label("发现设备");
    accept_mouse=gtk_button_new_with_label("允许本次控制");
    suffix(share_status,accept_mouse);suffix(share_status,toggle_mouse);gtk_widget_hide(accept_mouse);
    g_signal_connect_swapped(toggle_mouse,"clicked",G_CALLBACK(toggle_discovery),NULL);
    g_signal_connect_swapped(accept_mouse,"clicked",G_CALLBACK(approve_mouse),NULL);
    placement=row(mouse_group,"对方位置",SLIDERS);
    side_picker=GTK_DROP_DOWN(gtk_drop_down_new_from_strings((const char*[]){"左","右","上","下",NULL}));
    gtk_drop_down_set_selected(side_picker,1);
    enter_mouse=gtk_button_new_with_label("进入桌面");
    suffix(placement,GTK_WIDGET(side_picker));suffix(placement,enter_mouse);
    gtk_widget_hide(GTK_WIDGET(placement));
    g_signal_connect_swapped(enter_mouse,"clicked",G_CALLBACK(enter_remote),NULL);
}
