using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;

namespace GimDvr.AndroidApp;

internal static class Nui
{
    public static readonly Color Background=Color.Rgb(13,19,24),Surface=Color.Rgb(23,32,39),Raised=Color.Rgb(31,43,52),Text=Color.Rgb(230,238,240),Muted=Color.Rgb(148,167,177),Accent=Color.Rgb(143,222,183),Border=Color.Rgb(55,73,83),Danger=Color.Rgb(240,150,150);
    public static int Dp(Context context,float value)=>(int)(value*(context.Resources?.DisplayMetrics?.Density??1)+.5f);
    public static LinearLayout Column(Context c,int padding=0){var v=new LinearLayout(c){Orientation=Orientation.Vertical};if(padding>0)v.SetPadding(Dp(c,padding),Dp(c,padding),Dp(c,padding),Dp(c,padding));return v;}
    public static LinearLayout Row(Context c){var row=new LinearLayout(c){Orientation=Orientation.Horizontal};row.SetGravity(GravityFlags.CenterVertical);return row;}
    public static GradientDrawable Panel(Color color,int radius=10,Context? context=null)
    {
        var d=new GradientDrawable();d.SetColor(color);d.SetCornerRadius(context is null?radius:Dp(context,radius));d.SetStroke(1,Border);return d;
    }
    public static TextView Label(Context c,string text,float size=14,Color? color=null)
    {
        var v=new TextView(c){Text=text,TextSize=size,Gravity=GravityFlags.CenterVertical};v.SetTextColor(color??Text);v.SetIncludeFontPadding(false);return v;
    }
    public static Button Button(Context c,string text,Action? click=null,bool primary=false)
    {
        var b=new Button(c){Text=text,TextSize=13};b.SetAllCaps(false);b.SetTextColor(primary?Background:Text);b.SetPadding(Dp(c,12),0,Dp(c,12),0);b.SetMinHeight(Dp(c,44));b.SetMinimumHeight(Dp(c,44));b.SetMinWidth(0);b.SetMinimumWidth(0);b.Background=Panel(primary?Accent:Raised,8,c);b.StateListAnimator=null;if(click is not null)b.Click+=(_,_)=>click();return b;
    }
    public static ImageButton Icon(Context c,string kind,string description,Action? click=null)
    {
        var b=new ImageButton(c){ContentDescription=description};b.SetPadding(Dp(c,11),Dp(c,11),Dp(c,11),Dp(c,11));b.SetImageDrawable(new NativeIcon(kind,Text));b.Background=Panel(Raised,8,c);if(click is not null)b.Click+=(_,_)=>click();return b;
    }
    public static EditText Input(Context c,string hint,string? value=null,bool password=false)
    {
        var v=new EditText(c){Hint=hint,Text=value??"",TextSize=14};v.SetSingleLine(true);v.SetTextColor(Text);v.SetHintTextColor(Muted);v.SetPadding(Dp(c,12),Dp(c,8),Dp(c,12),Dp(c,8));v.Background=Panel(Background,8,c);if(password)v.InputType=global::Android.Text.InputTypes.ClassText|global::Android.Text.InputTypes.TextVariationPassword;return v;
    }
    public static LinearLayout.LayoutParams Fill(Context c,int height=-2,int marginBottom=0)
    {var p=new LinearLayout.LayoutParams(-1,height<0?height:Dp(c,height));p.BottomMargin=Dp(c,marginBottom);return p;}
    public static LinearLayout.LayoutParams Cell(Context c,int width=44,int height=44,int right=4)
    {var p=new LinearLayout.LayoutParams(Dp(c,width),Dp(c,height));p.RightMargin=Dp(c,right);return p;}
    public static void Toast(Activity c,string text){if(!c.IsFinishing&&!c.IsDestroyed)global::Android.Widget.Toast.MakeText(c,text,ToastLength.Long)?.Show();}
}

internal sealed class NativeIcon(string kind,Color color):Drawable
{
    readonly Paint paint=new(PaintFlags.AntiAlias){Color=color,StrokeWidth=1.8f,StrokeCap=Paint.Cap.Round!,StrokeJoin=Paint.Join.Round!};
    public override void Draw(Canvas canvas)
    {
        canvas.Save();canvas.Translate(Bounds.Left,Bounds.Top);canvas.Scale(Bounds.Width()/24f,Bounds.Height()/24f);paint.SetStyle(Paint.Style.Stroke);
        using var path=new global::Android.Graphics.Path();
        switch(kind)
        {
            case "power":canvas.DrawLine(12,3,12,12,paint);canvas.DrawArc(new RectF(4,4,20,21),-48,276,false,paint);break;
            case "snapshot":path.MoveTo(3,7);path.LineTo(8,7);path.LineTo(10,4);path.LineTo(14,4);path.LineTo(16,7);path.LineTo(21,7);path.LineTo(21,21);path.LineTo(3,21);path.Close();canvas.DrawPath(path,paint);canvas.DrawCircle(12,13,4,paint);break;
            case "full":foreach(var line in new[]{new[]{4f,9,4,4,9,4},new[]{15f,4,20,4,20,9},new[]{20f,15,20,20,15,20},new[]{9f,20,4,20,4,15}}){path.MoveTo(line[0],line[1]);path.LineTo(line[2],line[3]);path.LineTo(line[4],line[5]);}canvas.DrawPath(path,paint);break;
            case "back":path.MoveTo(14,5);path.LineTo(7,12);path.LineTo(14,19);canvas.DrawPath(path,paint);break;
            case "more":paint.SetStyle(Paint.Style.Fill);canvas.DrawCircle(12,5,1.6f,paint);canvas.DrawCircle(12,12,1.6f,paint);canvas.DrawCircle(12,19,1.6f,paint);break;
            case "up":path.MoveTo(5,15);path.LineTo(12,8);path.LineTo(19,15);canvas.DrawPath(path,paint);break;
            case "down":path.MoveTo(5,9);path.LineTo(12,16);path.LineTo(19,9);canvas.DrawPath(path,paint);break;
            case "left":path.MoveTo(15,5);path.LineTo(8,12);path.LineTo(15,19);canvas.DrawPath(path,paint);break;
            case "right":path.MoveTo(9,5);path.LineTo(16,12);path.LineTo(9,19);canvas.DrawPath(path,paint);break;
            case "stop":canvas.DrawRoundRect(new RectF(6,6,18,18),2,2,paint);break;
            default:canvas.DrawCircle(12,12,8,paint);break;
        }
        canvas.Restore();
    }
    public override void SetAlpha(int alpha)=>paint.Alpha=alpha;
    public override void SetColorFilter(ColorFilter? filter)=>paint.SetColorFilter(filter);
    public override int Opacity=>(int)Format.Translucent;
}

internal sealed class NativeVideoFrame(Context context):FrameLayout(context)
{
    protected override void OnMeasure(int widthMeasureSpec,int heightMeasureSpec)
    {
        var width=MeasureSpec.GetSize(widthMeasureSpec);var height=(int)Math.Round(width*9d/16);
        base.OnMeasure(widthMeasureSpec,MeasureSpec.MakeMeasureSpec(height,MeasureSpecMode.Exactly));
    }
}
