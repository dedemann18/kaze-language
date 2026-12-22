using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

sealed partial class Runtime {
    Desktop desktop;

    public void FinishWindows() {
        if(desktop!=null) {
            desktop.Dispose();
            desktop=null;
        }
    }

    object WindowCommand(string name,object[] args) {
        if(desktop==null) {
            if(name!="window") throw new Exception("Create a window first with window(\"My app\", 480, 320).");
            desktop=new Desktop();
        }
        if(name=="nextEvent") {
            Flush();
            return desktop.Next(Cancel);
        }
        if(name=="drawImage" || name=="saveFrame")args[0]=PathFor(args[0]);
        return desktop.Send(name,args);
    }

    // One message pump per running GUI program. Kaze code stays on its worker,
    // so the window can repaint and accept clicks even during wait() or file I/O.
    sealed partial class Desktop : IDisposable {
        static readonly HashSet<string> drawing=new HashSet<string>{"clearScreen","gradient","circle","rectangle","line","drawText","drawImage","render","windowOpen","keyDown","mouseX","mouseY","mouseDown","saveFrame"};
        readonly BlockingCollection<string> events=new BlockingCollection<string>();
        readonly Dictionary<string,Control> widgets=new Dictionary<string,Control>();
        readonly Thread thread;
        Control dispatcher;
        Stage form;
        bool closed;
        float scale;
        public Desktop() {
            Exception failure=null;
            using(var ready=new ManualResetEventSlim()) {
                thread=new Thread(delegate() {
                    try {
                        dispatcher=new Control();
                        var handle=dispatcher.Handle;
                    } catch(Exception e) { failure=e; }
                    finally { ready.Set(); }
                    if(failure!=null) return;
                    try { Application.Run(); }
                    finally {
                        ResetCanvas();if(form!=null) form.Dispose();
                        dispatcher.Dispose();
                    }
                });
                thread.IsBackground=true;
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.Wait();
                if(failure!=null) throw failure;
            }
        }
        public void Dispose() {
            dispatcher.Invoke(new Action(Application.ExitThread));
            thread.Join();
            events.Dispose();
        }
        public string Next(CancellationToken cancel) {
            Send("showWindow",null);
            return events.Take(cancel);
        }
        public object Send(string name,object[] args) {
            try {
                return dispatcher.Invoke(new Func<object>(()=>Command(name,args)));
            } catch(System.Reflection.TargetInvocationException e) { throw e.InnerException ?? e; }
        }
        int Px(object value,bool size) {
            int n=Int(value);
            if(n<(size ? 1 : -16000) || n>16000) throw new Exception("Use positive sizes and coordinates within 16000 pixels.");
            return (int)Math.Round(n*scale);
        }
        void Close() {
            if(closed) return;
            form.Hide();
            SignalClosed();
        }
        void SignalClosed() {
            if(closed) return;
            closed=true;
            string ignored;
            while(events.TryTake(out ignored)) {}
            events.Add("");
        }
        static Color Paint(string code) {
            int rgb;
            if(code.Length!=7 || code[0]!='#' || !int.TryParse(code.Substring(1),System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture,out rgb)) throw new Exception("Use a color like #5865FF.");
            return Color.FromArgb(255,Color.FromArgb(rgb));
        }
        object Command(string name,object[] a) {
            if(name=="window") {
                if(form!=null && !closed) throw new Exception("Close the current window before creating another one.");
                ResetCanvas();if(form!=null) form.Dispose();
                widgets.Clear();
                string ignored;
                while(events.TryTake(out ignored)) {}
                closed=false;
                form=new Stage { Text=Text(a[0]), StartPosition=FormStartPosition.CenterScreen,
                    FormBorderStyle=FormBorderStyle.FixedSingle, MaximizeBox=false, AutoScaleMode=AutoScaleMode.None,
                    BackColor=Paint("#20232B"), ForeColor=Color.White, Font=SystemFonts.MessageBoxFont };
                Events();
                using(var g=form.CreateGraphics()) scale=g.DpiX/96f;
                form.ClientSize=new Size(Px(a[1],true),Px(a[2],true));
                form.FormClosing+=(s,e)=>{
                    if(e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; Close(); }
                };
                // A system WM_CLOSE can be reported as TaskManagerClosing.
                // Wake nextEvent even if Windows disposes the form directly.
                form.FormClosed+=(s,e)=>SignalClosed();
                return null;
            }
            if(form==null) throw new Exception("Create a window first.");
            switch(name) {
                case "showWindow":
                    if(!closed && !form.Visible) form.Show();
                    if(closed && events.Count==0) events.Add("");
                    return null;
                case "closeWindow": Close(); return null;
                case "windowTitle": form.Text=Text(a[0]); return null;
                case "background": form.BackColor=Paint(Text(a[0])); return null;
            }
            if(drawing.Contains(name))return Draw(name,a);
            string id=Text(a[0]);
            if(string.IsNullOrWhiteSpace(id)) throw new Exception("Give each control a nonempty name.");
            Control c;
            if(a.Length==6) {
                if(widgets.ContainsKey(id)) throw new Exception("A control named '"+id+"' already exists.");
                var bounds=new Rectangle(Px(a[2],false),Px(a[3],false),Px(a[4],true),Px(a[5],true));
                switch(name) {
                    case "label": c=new Label {TextAlign=ContentAlignment.MiddleLeft}; break;
                    case "button":
                        var button=new Button { FlatStyle=FlatStyle.Flat, BackColor=Paint("#8DD9CC"), ForeColor=Paint("#14232A") };
                        button.FlatAppearance.BorderSize=0;
                        button.Click+=(s,e)=>events.Add(id);
                        c=button; break;
                    case "checkBox":
                        var check=new CheckBox();
                        check.Click+=(s,e)=>events.Add(id);
                        c=check; break;
                    case "textBox": case "textArea":
                        c=new TextBox { Multiline=name=="textArea", AutoSize=false, AcceptsReturn=true,
                            ScrollBars=name=="textArea" ? ScrollBars.Vertical : ScrollBars.None,
                            BorderStyle=BorderStyle.FixedSingle, MaxLength=0, ForeColor=Color.White, BackColor=Paint("#303540") };
                        break;
                    default: throw new Exception("Unknown control.");
                }
                c.Name=c.AccessibleName=id;
                c.Bounds=bounds;
                c.Text=Format(a[1]);
                widgets.Add(id,c);
                form.Controls.Add(c);
                return null;
            }
            if(!widgets.TryGetValue(id,out c)) throw new Exception("No control named '"+id+"'.");
            switch(name) {
                case "getText": return c.Text;
                case "setText": c.Text=Format(a[1]); break;
                case "setEnabled": c.Enabled=Truth(a[1]); break;
                case "setVisible": c.Visible=Truth(a[1]); break;
                case "setColors": c.ForeColor=Paint(Text(a[1])); c.BackColor=Paint(Text(a[2])); break;
                case "isChecked": case "setChecked":
                    if(!(c is CheckBox)) throw new Exception(id+" is not a check box.");
                    if(name=="isChecked") return ((CheckBox)c).Checked;
                    ((CheckBox)c).Checked=Truth(a[1]); break;
                default: throw new Exception("Unknown window operation.");
            }
            return null;
        }
    }
}
