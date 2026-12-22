using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Collections.Generic;
sealed partial class Runtime {
    sealed partial class Desktop {
        sealed class Stage : Form {
            public Bitmap Frame;
            public Stage(){ DoubleBuffered=true; KeyPreview=true; }
            protected override void OnPaintBackground(PaintEventArgs e){
                if(Frame==null)base.OnPaintBackground(e);
                else e.Graphics.DrawImageUnscaled(Frame,0,0);
            }
        }
        Bitmap back;
        Graphics brush;
        HashSet<Keys> pressed=new HashSet<Keys>();
        bool down;
        void ResetCanvas(){
            if(brush!=null)brush.Dispose();
            if(back!=null)back.Dispose();
            if(form!=null && form.Frame!=null)form.Frame.Dispose();
            back=null;brush=null;pressed.Clear();down=false;
        }
        void Events(){
            form.KeyDown+=(s,e)=>pressed.Add(e.KeyCode);
            form.KeyUp+=(s,e)=>pressed.Remove(e.KeyCode);
            form.MouseDown+=(s,e)=>down=e.Button==MouseButtons.Left;
            form.MouseUp+=(s,e)=>down=false;
            form.Deactivate+=delegate{pressed.Clear();down=false;};
        }
        float F(object x){return (float)Num(x);}
        object Draw(string op,object[] a){
            if(op=="windowOpen"){if(!closed && !form.Visible)form.Show();return !closed;}
            if(op=="keyDown"){
                Keys key;
                if(!Enum.TryParse(Text(a[0]),true,out key))throw new Exception("Use a key name like Space or Left.");
                return pressed.Contains(key);
            }
            if(op=="mouseDown")return down;
            if(op=="mouseX"||op=="mouseY"){
                var p=form.PointToClient(Cursor.Position);
                return (double)(op=="mouseX"?p.X:p.Y)/scale;
            }
            if(closed)return null;
            if(back==null){
                int w=form.ClientSize.Width,h=form.ClientSize.Height;
                if((long)w*h>16000000)throw new Exception("Use a smaller drawing window.");
                back=new Bitmap(w,h);form.Frame=new Bitmap(w,h);
                brush=Graphics.FromImage(back);
                brush.ScaleTransform(scale,scale);
                brush.SmoothingMode=SmoothingMode.AntiAlias;
                brush.Clear(form.BackColor);
            }
            switch(op){
                case "clearScreen":brush.Clear(Paint(Text(a[0])));break;
                case "gradient":
                    var bounds=new RectangleF(0,0,back.Width/scale,back.Height/scale);
                    using(var fill=new LinearGradientBrush(bounds,Paint(Text(a[0])),Paint(Text(a[1])),90f))brush.FillRectangle(fill,bounds);break;
                case "circle":
                    float radius=F(a[2]);
                    using(var fill=new SolidBrush(Paint(Text(a[3]))))brush.FillEllipse(fill,F(a[0])-radius,F(a[1])-radius,radius*2,radius*2);break;
                case "rectangle":
                    using(var fill=new SolidBrush(Paint(Text(a[4]))))brush.FillRectangle(fill,F(a[0]),F(a[1]),F(a[2]),F(a[3]));break;
                case "line":
                    using(var pen=new Pen(Paint(Text(a[4])),2))brush.DrawLine(pen,F(a[0]),F(a[1]),F(a[2]),F(a[3]));break;
                case "drawText":
                    using(var fill=new SolidBrush(Paint(Text(a[4]))))
                    using(var font=new Font("Segoe UI",F(a[3])))brush.DrawString(Format(a[0]),font,fill,F(a[1]),F(a[2]));break;
                case "drawImage":
                    using(var pic=Image.FromFile(Text(a[0])))brush.DrawImage(pic,F(a[1]),F(a[2]),F(a[3]),F(a[4]));break;
                case "saveFrame":SavePng(back,Text(a[0]));break;
                case "render":
                    using(var screen=Graphics.FromImage(form.Frame))screen.DrawImageUnscaled(back,0,0);
                    if(!form.Visible)form.Show();form.Invalidate();break;
                default:throw new Exception("Unknown drawing operation.");
            }
            return null;
        }
    }
}
