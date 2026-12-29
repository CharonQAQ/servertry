#include <adwaita.h>
#include <gdk/x11/gdkx.h>
#include <X11/extensions/scrnsaver.h>
#include <sys/sysinfo.h>
#include <sys/statvfs.h>
#include <stdio.h>
#include <string.h>

#define APP_ID "io.github.charonqaq.servertry"
static GtkApplication *app;
static GtkWindow *panel;
static GPtrArray *covers;
static GListModel *screens;
static AdwPreferencesPage *page;
static AdwPreferencesGroup *screen_group;
static AdwActionRow *status_row, *uptime_row, *space_row, *idle_row;
static GtkSwitch *automatic;
static GtkSpinButton *duration;
static GtkWidget *pause_button;
static GKeyFile *settings;
static char *path;
static gboolean paused, timer_ready, pending, smoke, was_minimized, start_black;
static gint64 armed;
static guint interval, refresh_id;
static Display *xdisplay;
static XScreenSaverInfo *xinfo;
static GDBusProxy *idle_proxy;

static gboolean covered(void) { return covers->len > 0; }
static gboolean enabled(void) { return gtk_switch_get_active(automatic); }
static void rearm(void) { armed = g_get_monotonic_time(); }
static void restore(void) {
    if (!covered()) return;
    while (covered()) {
        GtkWindow *w = g_ptr_array_steal_index_fast(covers, covers->len - 1);
        gtk_window_destroy(w);
    }
    rearm();
    gtk_window_present(panel);
    if (was_minimized) gtk_window_minimize(panel);
}
static gboolean close_cover(GtkWindow *w, gpointer data) {
    restore();
    return TRUE;
}
static gboolean on_key(GtkEventControllerKey *controller, guint key, guint code,
                       GdkModifierType mods, gpointer data) {
    if (key != GDK_KEY_Escape) return FALSE;
    restore();
    return TRUE;
}
static void on_click(GtkGestureClick *gesture, int n, double x, double y, gpointer data) {
    if (n == 2) restore();
}
static void update_status(void);
static void stop_mouse(void);
static void cover(void) {
    stop_mouse();
    if (covered() || !g_list_model_get_n_items(screens)) return;
    GdkSurface *surface = gtk_native_get_surface(GTK_NATIVE(panel));
    was_minimized = surface && (gdk_toplevel_get_state(GDK_TOPLEVEL(surface)) & GDK_TOPLEVEL_STATE_MINIMIZED);
    gtk_widget_set_visible(GTK_WIDGET(panel), FALSE);
    for (guint i = 0; i < g_list_model_get_n_items(screens); i++) {
        g_autoptr(GdkMonitor) monitor = g_list_model_get_item(screens, i);
        GtkWindow *w = GTK_WINDOW(gtk_application_window_new(app));
        g_ptr_array_add(covers, w);
        gtk_window_set_decorated(w, FALSE);
        gtk_widget_add_css_class(GTK_WIDGET(w), "blackout");
        gtk_widget_set_cursor_from_name(GTK_WIDGET(w), "none");
        GtkEventController *keys = gtk_event_controller_key_new();
        g_signal_connect(keys, "key-pressed", G_CALLBACK(on_key), NULL);
        gtk_widget_add_controller(GTK_WIDGET(w), keys);
        GtkGesture *click = gtk_gesture_click_new();
        gtk_gesture_single_set_button(GTK_GESTURE_SINGLE(click), GDK_BUTTON_PRIMARY);
        g_signal_connect(click, "pressed", G_CALLBACK(on_click), NULL);
        gtk_widget_add_controller(GTK_WIDGET(w), GTK_EVENT_CONTROLLER(click));
        g_signal_connect(w, "close-request", G_CALLBACK(close_cover), NULL);
        gtk_window_fullscreen_on_monitor(w, monitor);
        gtk_window_present(w);
    }
}

// Minimal desktop installations often omit the extended symbolic icon theme.
// Draw the same monochrome marks at the widget's scale and foreground color.
typedef enum { MOON, CLOCK, SLIDERS, DISPLAY, UPTIME, DRIVE, SUN } Symbol;
static void mark(GtkDrawingArea *area, cairo_t *cr, int w, int h, gpointer data) {
    GdkRGBA color;
    gtk_widget_get_color(GTK_WIDGET(area), &color);
    gdk_cairo_set_source_rgba(cr,&color);
    cairo_scale(cr,w/20.,h/20.);
    cairo_set_line_width(cr,1.65);
    cairo_set_line_join(cr,CAIRO_LINE_JOIN_ROUND);
    cairo_set_line_cap(cr,CAIRO_LINE_CAP_ROUND);
    switch (GPOINTER_TO_INT(data)) {
        case MOON:
            cairo_move_to(cr,10,2.5);
            cairo_curve_to(cr,5,2.5,2.5,6,2.5,10);
            cairo_curve_to(cr,2.5,19.5,16,20,17.5,10);
            cairo_curve_to(cr,12.5,12.5,7.5,7.5,10,2.5);
            break;
        case CLOCK:
        case UPTIME:
            cairo_arc(cr,10,10,7.2,0,2*G_PI);
            cairo_move_to(cr,10,5.8); cairo_line_to(cr,10,10); cairo_line_to(cr,13,11.5);
            if (GPOINTER_TO_INT(data)==UPTIME) {
                cairo_move_to(cr,2,16); cairo_line_to(cr,4,18); cairo_line_to(cr,8,14);
            }
            break;
        case SLIDERS:
            for (int i=0;i<2;i++) {
                int y=6+i*8,x=7+i*6;
                cairo_move_to(cr,2,y); cairo_line_to(cr,x-2,y);
                cairo_move_to(cr,18,y); cairo_line_to(cr,x+2,y);
                cairo_arc(cr,x,y,2,0,2*G_PI);
            }
            break;
        case DISPLAY:
            cairo_rectangle(cr,2,3,16,11);
            cairo_move_to(cr,10,14); cairo_line_to(cr,10,17);
            cairo_move_to(cr,6,17); cairo_line_to(cr,14,17);
            break;
        case DRIVE:
            cairo_rectangle(cr,2,11,16,5);
            cairo_move_to(cr,2,11); cairo_line_to(cr,5,4); cairo_line_to(cr,15,4); cairo_line_to(cr,18,11);
            cairo_move_to(cr,5,13.5); cairo_line_to(cr,6,13.5);
            break;
        case SUN:
            cairo_arc(cr,10,10,4,0,2*G_PI);
            cairo_translate(cr,10,10);
            for (int i=0;i<8;i++) {
                cairo_move_to(cr,6.5,0); cairo_line_to(cr,8.5,0); cairo_rotate(cr,G_PI/4);
            }
            break;
    }
    cairo_stroke(cr);
}
static AdwActionRow *row(AdwPreferencesGroup *group, const char *title, Symbol icon) {
    AdwActionRow *r = ADW_ACTION_ROW(adw_action_row_new());
    adw_preferences_row_set_title(ADW_PREFERENCES_ROW(r), title);
    adw_preferences_row_set_use_markup(ADW_PREFERENCES_ROW(r), FALSE);
    GtkWidget *glyph = gtk_drawing_area_new();
    gtk_widget_set_size_request(glyph,18,18);
    gtk_widget_set_valign(glyph,GTK_ALIGN_CENTER);
    gtk_drawing_area_set_draw_func(GTK_DRAWING_AREA(glyph),mark,GINT_TO_POINTER(icon),NULL);
    adw_action_row_add_prefix(r, glyph);
    adw_preferences_group_add(group, GTK_WIDGET(r));
    return r;
}
static AdwPreferencesGroup *group_new(const char *title) {
    AdwPreferencesGroup *g = ADW_PREFERENCES_GROUP(adw_preferences_group_new());
    adw_preferences_group_set_title(g, title);
    adw_preferences_page_add(page, g);
    return g;
}
static void suffix(AdwActionRow *row, GtkWidget *w) {
    gtk_widget_set_valign(w, GTK_ALIGN_CENTER);
    adw_action_row_add_suffix(row, w);
}
#include "mouse.h"

static void list_screens(void) {
    if (screen_group) adw_preferences_page_remove(page, screen_group);
    screen_group = group_new("显示器");
    for (guint i = 0; i < g_list_model_get_n_items(screens); i++) {
        g_autoptr(GdkMonitor) m = g_list_model_get_item(screens, i);
        GdkRectangle r;
        gdk_monitor_get_geometry(m, &r);
        const char *name = gdk_monitor_get_model(m);
        g_autofree char *title = g_strdup_printf("%u   %s", i+1, name ? name : "显示器");
        g_autofree char *detail = g_strdup_printf("%d × %d   ·   位置 (%d, %d)",r.width,r.height,r.x,r.y);
        adw_action_row_set_subtitle(row(screen_group,title,DISPLAY),detail);
    }
}
static void changed(GListModel *list, guint pos, guint removed, guint added, gpointer data) {
    stop_mouse();
    restore();
    rearm();
    list_screens();
}
static void update_status(void) {
    gboolean active = timer_ready && enabled();
    gtk_widget_set_sensitive(GTK_WIDGET(automatic),timer_ready);
    gtk_widget_set_sensitive(GTK_WIDGET(duration),active);
    gtk_widget_set_sensitive(pause_button,active);
    gtk_button_set_label(GTK_BUTTON(pause_button),paused ? "恢复" : "暂停");
    adw_action_row_set_subtitle(idle_row,timer_ready ? "最小化窗口后继续计时" : "桌面未提供空闲时间，可手动纯黑");
    g_autofree char *summary = g_strdup_printf("空闲 %u 分钟后纯黑",interval);
    adw_action_row_set_subtitle(status_row,poll_id ? "鼠标共享期间暂停自动纯黑" : !active ? "手动模式" : paused ? "计时已暂停" : summary);
}
static void save_settings(void) {
    interval = gtk_spin_button_get_value_as_int(duration);
    rearm();
    update_status();
    if (smoke) return;
    g_key_file_set_boolean(settings,"display","enabled",enabled());
    g_key_file_set_integer(settings,"display","minutes",interval);
    g_autofree char *dir = g_path_get_dirname(path);
    if (g_mkdir_with_parents(dir,0700) || !g_key_file_save_to_file(settings,path,NULL))
        adw_action_row_set_subtitle(status_row,"设置仅本次有效，无法写入配置目录");
}
static void toggle_pause(void) { paused = !paused; rearm(); update_status(); }

static gboolean due(gint64 now, gint64 since, guint minutes, guint64 idle_ms) {
    return minutes && now - since >= (gint64)minutes * 60 * G_USEC_PER_SEC &&
           idle_ms >= (guint64)minutes * 60000;
}
static void sample_idle(gboolean ok, guint64 idle_ms) {
    if (timer_ready != ok) {
        timer_ready = ok;
        rearm();
        update_status();
    }
    if (!poll_id && ok && enabled() && !paused && !covered() && due(g_get_monotonic_time(),armed,interval,idle_ms))
        cover();
}
static void idle_reply(GObject *obj, GAsyncResult *result, gpointer data) {
    g_autoptr(GVariant) reply = g_dbus_proxy_call_finish(G_DBUS_PROXY(obj),result,NULL);
    pending = FALSE;
    if (!panel) return;
    guint64 ms = 0;
    gboolean valid = reply && g_variant_is_of_type(reply,G_VARIANT_TYPE("(t)"));
    if (valid) g_variant_get(reply,"(t)",&ms);
    sample_idle(valid,ms);
}
static void init_idle(void) {
    GdkDisplay *display = gdk_display_get_default();
    if (GDK_IS_X11_DISPLAY(display) && !g_getenv("WAYLAND_DISPLAY")) {
        xdisplay = gdk_x11_display_get_xdisplay(display);
        int event, error;
        if (XScreenSaverQueryExtension(xdisplay,&event,&error)) xinfo = XScreenSaverAllocInfo();
    } else {
        idle_proxy = g_dbus_proxy_new_for_bus_sync(G_BUS_TYPE_SESSION,
            G_DBUS_PROXY_FLAGS_DO_NOT_LOAD_PROPERTIES | G_DBUS_PROXY_FLAGS_DO_NOT_AUTO_START,
            NULL,"org.gnome.Mutter.IdleMonitor","/org/gnome/Mutter/IdleMonitor/Core",
            "org.gnome.Mutter.IdleMonitor",NULL,NULL);
    }
}
static gboolean tick(gpointer data) {
    static guint counter;
    if (!panel) return G_SOURCE_REMOVE;
    if (covered()) return G_SOURCE_CONTINUE;
    if ((counter++ % 15) == 0) {
        struct sysinfo info;
        if (sysinfo(&info)==0) {
            g_autofree char *time = g_strdup_printf("%ld 小时 %ld 分钟",info.uptime/3600,info.uptime/60%60);
            adw_action_row_set_subtitle(uptime_row,time);
        }
        struct statvfs fs;
        if (statvfs(g_get_home_dir(),&fs)==0) {
            g_autofree char *free_space = g_format_size((guint64)fs.f_bavail*fs.f_frsize);
            adw_action_row_set_subtitle(space_row,free_space);
        }
    }
    if (timer_ready && (!enabled() || paused)) return G_SOURCE_CONTINUE;
    if (xinfo) {
        gboolean ok = XScreenSaverQueryInfo(xdisplay,DefaultRootWindow(xdisplay),xinfo);
        sample_idle(ok,ok ? xinfo->idle : 0);
    } else if (idle_proxy && !pending && (timer_ready || counter%15==1)) {
        pending = TRUE;
        g_dbus_proxy_call(idle_proxy,"GetIdletime",NULL,G_DBUS_CALL_FLAGS_NO_AUTO_START,900,NULL,idle_reply,NULL);
    }
    return G_SOURCE_CONTINUE;
}

static guint brightness_timer;
static gboolean apply_brightness(gpointer data) {
    GtkRange *range = GTK_RANGE(data);
    const char *tool = g_object_get_data(G_OBJECT(range),"tool");
    brightness_timer = 0;
    g_autofree char *value = g_strdup_printf("%d%%",(int)gtk_range_get_value(range));
    const char *argv[] = {tool,"-q","-c","backlight","set",value,NULL};
    int status = -1;
    if (!g_spawn_sync(NULL,(char **)argv,NULL,G_SPAWN_STDERR_TO_DEV_NULL,NULL,NULL,NULL,NULL,&status,NULL) ||
        !g_spawn_check_wait_status(status,NULL)) {
        gtk_widget_set_sensitive(GTK_WIDGET(range),FALSE);
        adw_action_row_set_subtitle(status_row,"亮度调整失败，请检查背光设备权限");
    }
    return G_SOURCE_REMOVE;
}
static void brightness(GtkRange *range, gpointer data) {
    if (brightness_timer) g_source_remove(brightness_timer);
    brightness_timer = g_timeout_add_full(G_PRIORITY_DEFAULT,150,apply_brightness,g_object_ref(range),g_object_unref);
}
static void add_brightness(AdwPreferencesGroup *group) {
    if (smoke) return;
    g_autofree char *tool = g_find_program_in_path("brightnessctl");
    if (!tool) return;
    const char *argv[] = {tool,"-c","backlight","-m","info",NULL};
    g_autofree char *out = NULL;
    int status = -1;
    if (!g_spawn_sync(NULL,(char **)argv,NULL,G_SPAWN_STDERR_TO_DEV_NULL,NULL,NULL,&out,NULL,&status,NULL) ||
        !g_spawn_check_wait_status(status,NULL) || !out) return;
    g_auto(GStrv) fields = g_strsplit(out,",",5);
    int percent;
    if (g_strv_length(fields)<5 || !g_str_equal(fields[1],"backlight") ||
        sscanf(fields[3],"%d",&percent)!=1 || percent<0 || percent>100) return;
    GtkWidget *slider = gtk_scale_new_with_range(GTK_ORIENTATION_HORIZONTAL,1,100,1);
    gtk_range_set_value(GTK_RANGE(slider),percent);
    gtk_widget_set_size_request(slider,160,-1);
    gtk_scale_set_draw_value(GTK_SCALE(slider),TRUE);
    gtk_scale_set_value_pos(GTK_SCALE(slider),GTK_POS_RIGHT);
    g_object_set_data_full(G_OBJECT(slider),"tool",g_strdup(tool),g_free);
    g_signal_connect(slider,"value-changed",G_CALLBACK(brightness),NULL);
    suffix(row(group,"内屏亮度",SUN),slider);
}
static void close_panel(void) {
    end_mouse();
    g_clear_pointer(&devices,g_hash_table_unref);
    if (refresh_id) g_source_remove(refresh_id);
    if (brightness_timer) { g_source_remove(brightness_timer); brightness_timer=0; }
    g_signal_handlers_disconnect_by_func(screens,changed,NULL);
    panel=NULL;
}
static void activate(GApplication *application, gpointer data) {
    if (panel) { restore(); gtk_window_present(panel); return; }
    gboolean dark = smoke && g_strcmp0(g_getenv("SERVERTRY_THEME"),"dark")==0;
    if (smoke) adw_style_manager_set_color_scheme(adw_style_manager_get_default(),
        dark ? ADW_COLOR_SCHEME_FORCE_DARK : ADW_COLOR_SCHEME_FORCE_LIGHT);
    panel = GTK_WINDOW(adw_application_window_new(GTK_APPLICATION(app)));
    gtk_window_set_title(panel,"servertry");
    gtk_window_set_default_size(panel,520,730);
    g_signal_connect(panel,"destroy",G_CALLBACK(close_panel),NULL);
    GtkWidget *layout = gtk_box_new(GTK_ORIENTATION_VERTICAL,0);
    adw_application_window_set_content(ADW_APPLICATION_WINDOW(panel),layout);
    GtkWidget *bar = adw_header_bar_new();
    gtk_box_append(GTK_BOX(layout),bar);
    adw_header_bar_set_title_widget(ADW_HEADER_BAR(bar),adw_window_title_new("servertry",VERSION));
    GtkWidget *button=gtk_button_new_with_label("立即纯黑");
    gtk_widget_add_css_class(button,"suggested-action");
    gtk_widget_add_css_class(button,"primary-action");
    adw_header_bar_pack_end(ADW_HEADER_BAR(bar),button);
    g_signal_connect_swapped(button,"clicked",G_CALLBACK(cover),NULL);
    page = ADW_PREFERENCES_PAGE(adw_preferences_page_new());
    gtk_widget_set_vexpand(GTK_WIDGET(page),TRUE);
    gtk_box_append(GTK_BOX(layout),GTK_WIDGET(page));
    GtkCssProvider *style=gtk_css_provider_new();
    gtk_css_provider_load_from_string(style,
        "window.blackout { background: #000; box-shadow: none; border: none; }"
        "button.primary-action { background: @window_fg_color; color: @window_bg_color; }"
        "button.primary-action:hover { opacity: 0.82; }");
    gtk_style_context_add_provider_for_display(gdk_display_get_default(),GTK_STYLE_PROVIDER(style),
                                               GTK_STYLE_PROVIDER_PRIORITY_APPLICATION);
    g_object_unref(style);
    AdwPreferencesGroup *g=group_new("屏幕保护");
    status_row=row(g,"纯黑遮罩",MOON);
    pause_button=gtk_button_new_with_label("暂停");
    g_signal_connect_swapped(pause_button,"clicked",G_CALLBACK(toggle_pause),NULL);
    suffix(status_row,pause_button);
    idle_row=row(g,"空闲后自动纯黑",CLOCK);
    automatic=GTK_SWITCH(gtk_switch_new());
    gtk_switch_set_active(automatic,dark || g_key_file_get_boolean(settings,"display","enabled",NULL));
    suffix(idle_row,GTK_WIDGET(automatic));
    adw_action_row_set_activatable_widget(idle_row,GTK_WIDGET(automatic));
    duration=GTK_SPIN_BUTTON(gtk_spin_button_new_with_range(1,1440,1));
    int n=g_key_file_get_integer(settings,"display","minutes",NULL);
    interval=n>0 && n<=1440 ? n : 10;
    gtk_spin_button_set_value(duration,interval);
    suffix(row(g,"等待分钟数",SLIDERS),GTK_WIDGET(duration));
    g_signal_connect_swapped(automatic,"notify::active",G_CALLBACK(save_settings),NULL);
    g_signal_connect_swapped(duration,"value-changed",G_CALLBACK(save_settings),NULL);
    adw_preferences_group_set_description(g,"按 Esc 或双击左键恢复。纯黑仅遮挡画面，不会锁屏或阻止睡眠。");
    init_idle();
    mouse_controls();
    if(!smoke)monitor_lock();
    g=group_new("主机状态");
    add_brightness(g);
    uptime_row=row(g,"开机运行时间",UPTIME);
    space_row=row(g,"磁盘可用空间",DRIVE);
    screens=gdk_display_get_monitors(gdk_display_get_default());
    g_signal_connect(screens,"items-changed",G_CALLBACK(changed),NULL);
    list_screens();
    rearm();
    update_status();
    tick(NULL);
    refresh_id=g_timeout_add_seconds(1,tick,NULL);
    gtk_window_present(panel);
    if (start_black) { start_black=FALSE; cover(); }
}
static void do_black(GSimpleAction *action,GVariant *parameter,gpointer data) {
    if (!panel) activate(G_APPLICATION(app),NULL);
    cover();
}
static void do_restore(GSimpleAction *action,GVariant *parameter,gpointer data) { restore(); }

static gboolean smoke_test(gpointer data) {
    if (!panel || !gtk_widget_get_mapped(GTK_WIDGET(panel)) ||
        gtk_widget_get_width(GTK_WIDGET(panel)) == 0) return G_SOURCE_CONTINUE;
    g_assert_true(due(61000000,1000000,1,60000));
    g_assert_false(due(61000000,1000000,1,59999));
    g_assert_false(due(61000000,2000000,1,90000));
    g_assert_true(timer_ready);
    g_assert_null(STNext());
    if(g_getenv("SERVERTRY_XVFB_TEST")&&xtest){
        receiving=TRUE;
        for(int i=0;i<4;i++){
            int dx[]={24,-24,0,0},dy[]={0,0,24,-24};
            receive_frame(1,i,32768);
            receive_frame(3,0,1);
            receive_frame(2,dx[i],dy[i]);
            g_assert_true(entered&&held==1);
            receive_frame(3,0,0);
            receive_frame(2,dx[i],dy[i]);
            g_assert_false(entered||held);
        }
        receiving=FALSE;
    }
    g_assert_true(gtk_widget_get_width(GTK_WIDGET(panel))>0);
    const char *file = g_getenv("SERVERTRY_PREVIEW");
    if (file) {
        GtkWidget *widget = GTK_WIDGET(panel);
        g_autoptr(GdkPaintable) paintable = gtk_widget_paintable_new(widget);
        GtkSnapshot *shot = gtk_snapshot_new();
        gdk_paintable_snapshot(paintable,shot,gtk_widget_get_width(widget),gtk_widget_get_height(widget));
        g_autoptr(GskRenderNode) node = gtk_snapshot_free_to_node(shot);
        if (!node) return G_SOURCE_CONTINUE;
        GskRenderer *renderer = gtk_native_get_renderer(GTK_NATIVE(widget));
        g_autoptr(GdkTexture) texture = gsk_renderer_render_texture(renderer,node,NULL);
        g_assert_true(gdk_texture_save_to_png(texture,file));
    }
    gtk_switch_set_active(automatic,TRUE);
    gtk_spin_button_set_value(duration,3);
    g_assert_true(interval==3);
    toggle_pause();
    sample_idle(TRUE,360000);
    g_assert_false(covered());
    toggle_pause();
    armed -= 181 * G_USEC_PER_SEC;
    sample_idle(TRUE,180000);
    g_assert_true(covered() && covers->len == g_list_model_get_n_items(screens));
    g_assert_false(on_key(NULL,GDK_KEY_space,0,0,NULL));
    g_assert_true(on_key(NULL,GDK_KEY_Escape,0,0,NULL));
    g_assert_false(covered());
    cover();
    on_click(NULL,1,0,0,NULL);
    g_assert_true(covered());
    on_click(NULL,2,0,0,NULL);
    g_assert_false(covered());
    g_print("PASS: Linux native window, idle, pause, screen count, Esc and double click\n");
    g_application_quit(G_APPLICATION(app));
    return G_SOURCE_REMOVE;
}
int main(int argc,char **argv) {
    smoke = argc==2 && g_str_equal(argv[1],"--smoke-test");
    const char *request = argc==2 && g_str_equal(argv[1],"--black") ? "black" :
                          argc==2 && g_str_equal(argv[1],"--restore") ? "restore" : NULL;
    g_set_application_name("servertry");
    app=GTK_APPLICATION(adw_application_new(APP_ID,smoke ? G_APPLICATION_NON_UNIQUE : G_APPLICATION_DEFAULT_FLAGS));
    covers=g_ptr_array_new();
    settings=g_key_file_new();
    path=g_build_filename(g_get_user_config_dir(),"servertry","settings.ini",NULL);
    if (!smoke) g_key_file_load_from_file(settings,path,G_KEY_FILE_NONE,NULL);
    const GActionEntry actions[]={{.name="black",.activate=do_black},{.name="restore",.activate=do_restore}};
    g_action_map_add_action_entries(G_ACTION_MAP(app),actions,G_N_ELEMENTS(actions),NULL);
    g_signal_connect(app,"activate",G_CALLBACK(activate),NULL);
    if (request) {
        if (!g_application_register(G_APPLICATION(app),NULL,NULL)) return 1;
        if (g_application_get_is_remote(G_APPLICATION(app)) || !strcmp(request,"restore")) {
            g_action_group_activate_action(G_ACTION_GROUP(app),request,NULL);
            GDBusConnection *bus = g_application_get_dbus_connection(G_APPLICATION(app));
            if (bus) g_dbus_connection_flush_sync(bus,NULL,NULL);
            return 0;
        }
        start_black=TRUE;
    }
    if (smoke) g_timeout_add(550,smoke_test,NULL);
    int code=g_application_run(G_APPLICATION(app),1,argv);
    if (xinfo) XFree(xinfo);
    g_clear_object(&idle_proxy);
    g_key_file_unref(settings);
    g_free(path);
    g_ptr_array_unref(covers);
    g_object_unref(app);
    return code;
}
