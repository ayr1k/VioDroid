using System.Collections.Generic;
sealed class CapturedKeys {
    readonly List<byte> pressed=new List<byte>();
    internal bool Queue(LinkedList<byte[]> moves,byte scan,bool down){
        if(down){if(!pressed.Contains(scan))pressed.Add(scan);}
        else if(!pressed.Remove(scan))return false;
        moves.AddLast(new byte[]{(byte)(down?129:128),scan,0,0,0});
        return true;
    }
    internal bool Release(LinkedList<byte[]> moves){
        if(pressed.Count==0)return false;
        for(int i=pressed.Count-1;i>=0;i--)moves.AddLast(new byte[]{128,pressed[i],0,0,0});
        pressed.Clear();return true;
    }
}
