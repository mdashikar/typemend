# A plain chat window for the demo (generic, not modelled on any real app).
import gi
gi.require_version('Gtk', '3.0')
from gi.repository import Gtk, Gdk, GLib
CSS = b"""
window { background: #eef1f5; }
.header { background: #ffffff; border-bottom: 1px solid #dde2e8; padding: 14px 18px; }
.name { font: 600 15px Inter; color: #1d2430; }
.status { font: 12px Inter; color: #7a8594; }
.them { background: #ffffff; border-radius: 14px; padding: 9px 13px; font: 14px Inter; color: #1d2430; }
.me { background: #3b6ef5; border-radius: 14px; padding: 9px 13px; font: 14px Inter; color: #ffffff; }
.composer { background: #ffffff; border-top: 1px solid #dde2e8; padding: 12px 14px; }
entry { font: 15px Inter; padding: 10px 12px; border-radius: 20px; border: 1px solid #d3d9e1; background: #f7f9fb; color: #1d2430; box-shadow: none; }
"""
class Chat(Gtk.Window):
    def __init__(self):
        super().__init__(title="Chat")
        self.set_default_size(760, 560)
        self.move(260, 150)
        prov = Gtk.CssProvider(); prov.load_from_data(CSS)
        Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), prov, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
        root = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        header = Gtk.Box(orientation=Gtk.Orientation.VERTICAL); header.get_style_context().add_class("header")
        n = Gtk.Label(label="Sam", xalign=0); n.get_style_context().add_class("name")
        s = Gtk.Label(label="online", xalign=0); s.get_style_context().add_class("status")
        header.pack_start(n, False, False, 0); header.pack_start(s, False, False, 0)
        root.pack_start(header, False, False, 0)
        self.list = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8, margin=18)
        scroll = Gtk.ScrolledWindow(); scroll.add(self.list)
        root.pack_start(scroll, True, True, 0)
        comp = Gtk.Box(); comp.get_style_context().add_class("composer")
        self.entry = Gtk.Entry(placeholder_text="Type a message")
        self.entry.connect("activate", self.send)
        comp.pack_start(self.entry, True, True, 0)
        root.pack_start(comp, False, False, 0)
        self.add(root)
        self.bubble("Are we still on for the review tomorrow?", me=False)
        self.connect("destroy", Gtk.main_quit)
    def bubble(self, text, me):
        l = Gtk.Label(label=text, xalign=0); l.set_line_wrap(True); l.set_max_width_chars(48)
        l.get_style_context().add_class("me" if me else "them")
        row = Gtk.Box(); row.pack_end(l, False, False, 0) if me else row.pack_start(l, False, False, 0)
        self.list.pack_start(row, False, False, 0); row.show_all()
    def send(self, e):
        t = e.get_text().strip()
        if t: self.bubble(t, me=True); e.set_text("")
w = Chat(); w.show_all(); Gtk.main()
