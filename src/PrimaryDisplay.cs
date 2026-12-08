using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

// RFB is the unrotated hardware scanout. The private Android input service
// addresses logical display 0, whose axes change with the foreground activity.
sealed class PrimaryDisplay {
    internal readonly int Turns;
    internal readonly bool Touch;
    internal readonly int Width,Height;
    internal PrimaryDisplay(int turns,bool touch,int width=0,int height=0){
        Turns=turns;Touch=touch;Width=width;Height=height;
    }
    internal static PrimaryDisplay Parse(string dump){
        bool touch=Regex.IsMatch(dump,@"(?m)^running\s*$");
        int fallback=-1;
        foreach(string raw in dump.Split('\n')){
            string line=raw.Trim();
            var orientation=Regex.Match(line,@"^SurfaceOrientation:\s*([0-3])\b");
            if(orientation.Success)fallback=int.Parse(orientation.Groups[1].Value);
            if(!Regex.IsMatch(line,@"\bdisplayId\s*=\s*0\b"))continue;
            var rotation=Regex.Match(line,@"\borientation\s*=\s*([0-3])\b");
            var size=Regex.Match(line,@"logicalFrame=\[0,\s*0,\s*(\d{1,4}),\s*(\d{1,4})\]");
            if(rotation.Success){
                int w=size.Success?int.Parse(size.Groups[1].Value):0;
                int h=size.Success?int.Parse(size.Groups[2].Value):0;
                return new PrimaryDisplay((4-int.Parse(rotation.Groups[1].Value))%4,touch,w,h);
            }
        }
        return new PrimaryDisplay(fallback<0?-1:(4-fallback)%4,touch);
    }
    internal static void Rotate(int turns,ref int x,ref int y){
        int a=x,b=y;
        switch(turns){
            case 1:x=32767-b;y=a;break;
            case 2:x=32767-a;y=32767-b;break;
            case 3:x=b;y=32767-a;break;
        }
    }
    // Account for letterboxing *inside* the guest framebuffer. Outer WPF
    // padding has already been excluded by MapPoint.
    internal static bool TouchPoint(int fw,int fh,int width,int height,bool captured,ref int x,ref int y){
        if(width<=0||height<=0||fw<=0||fh<=0)return true;
        double scale=Math.Min(fw/(double)width,fh/(double)height);
        double u=(x/32767.0-.5)*fw/(width*scale)+.5,v=(y/32767.0-.5)*fh/(height*scale)+.5;
        if(!captured&&(u<-.00001||v<-.00001||u>1.00001||v>1.00001))return false;
        x=(int)Math.Round(Math.Min(1,Math.Max(0,u))*32767);
        y=(int)Math.Round(Math.Min(1,Math.Max(0,v))*32767);
        return true;
    }
}

sealed partial class Session {
    internal PrimaryDisplay ReadPrimary(){
        return PrimaryDisplay.Parse(Exec("getprop init.svc.violetpointer; dumpsys input | grep -E 'Viewport .*displayId=0,|SurfaceOrientation:' | head -8"));
    }
}

sealed partial class Viewer {
    int turns,logicalWidth,logicalHeight;
    bool useTouch,touchDown;
    internal void AlignPrimary(int clockwise,bool touch,int width,int height){
        if(turns==clockwise&&useTouch==touch&&logicalWidth==width&&logicalHeight==height)return;
        ReleaseInput();
        turns=clockwise;useTouch=touch;logicalWidth=width;logicalHeight=height;
        surface.LayoutTransform=new RotateTransform(turns*90);
        NotifySize();
    }
    void NotifySize(){
        if(w==0||h==0)return;
        if((turns&1)!=0)SendPointer(130,h,w);else SendPointer(130,w,h);
    }
    void EndTouch(){
        if(touchDown){touchDown=false;SendPointer(190,0,0);}
    }
    bool PrimaryInput(byte mask,bool captured,int x,int y){
        // WPF GetPosition(surface) has already undone LayoutTransform, so
        // rotate the normalized physical point exactly once for Android.
        PrimaryDisplay.Rotate(turns,ref x,ref y);
        if(useTouch&&(mask==1||touchDown)){
            bool swap=(turns&1)!=0;
            if(!PrimaryDisplay.TouchPoint(swap?h:w,swap?w:h,logicalWidth,logicalHeight,captured||touchDown,ref x,ref y))return false;
            if(mask==1){
                SendPointer((byte)(touchDown?160:144),x,y);touchDown=true;
            }else{
                if(x!=lastX||y!=lastY)SendPointer(160,x,y);
                SendPointer(176,x,y);touchDown=false;
            }
        }else{
            if(useTouch&&mask==0&&queuedButtons==0)return true;
            SendPointer(mask,x,y);
        }
        lastX=x;lastY=y;return true;
    }
}
