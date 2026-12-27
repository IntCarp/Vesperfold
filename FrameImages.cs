using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal sealed partial class Frame {
    sealed class IconLoad {
        public Grid Slot;
        public Image Image;
        public string Path;
        public int Size;
    }
    // The STA lives only for a batch of requests. No waiting thread is needed
    // when a frame is empty or the user is done scrolling.
    static readonly Queue<Action> iconWork=new Queue<Action>();
    static bool workerAlive;
    readonly List<IconLoad> pendingImages=new List<IconLoad>();
    volatile int iconEpoch;
    bool imagesQueued;
    static void QueueIcon(Action job){
        lock(iconWork){
            iconWork.Enqueue(job);
            if(workerAlive){Monitor.Pulse(iconWork);return;}
            workerAlive=true;
            var reader=new Thread(DecodeIcons){IsBackground=true,Name="Vesperfold.Icons",Priority=ThreadPriority.BelowNormal};
            reader.SetApartmentState(ApartmentState.STA);reader.Start();
        }
    }
    static void DecodeIcons(){
        for(;;){
            Action job;
            lock(iconWork){
                if(iconWork.Count==0)Monitor.Wait(iconWork,1800);
                if(iconWork.Count==0){workerAlive=false;return;}
                job=iconWork.Dequeue();
            }
            try{job();}catch(Exception){}
        }
    }
    void ImageFor(Grid slot,Image image,string p,int size){
        if(Desk.Testing){image.Source=ShellIcons.Get(p,size);return;}
        var prior=ShellIcons.Cached(p,size);
        if(prior!=null){image.Source=prior;return;}
        pendingImages.Add(new IconLoad{Slot=slot,Image=image,Path=p,Size=size});
    }
    void ScheduleImages(){
        if(imagesQueued||pendingImages.Count==0||!IsVisible||!viewer.IsVisible||Desk.Closing)return;
        imagesQueued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
            imagesQueued=false;
            if(!IsVisible||!viewer.IsVisible||Desk.Closing||pendingImages.Count==0)return;
            double prefetch=Row;
            for(int i=0;i<pendingImages.Count;){
                var request=pendingImages[i];
                var start=request.Slot.TranslatePoint(new Point(),viewer);
                // Measure after layout. Keep one row beyond the viewport ready.
                if(start.Y>viewer.ActualHeight+prefetch||start.Y+request.Slot.Height< -prefetch){i++;continue;}
                pendingImages.RemoveAt(i);
                LoadIcon(request);
            }
        }));
    }
    void LoadIcon(IconLoad request){
        int generation=iconEpoch;
        QueueIcon(delegate{
            if(generation!=iconEpoch||Desk.Closing)return;
            var bitmap=ShellIcons.Get(request.Path,request.Size);
            if(generation!=iconEpoch||Desk.Closing)return;
            Desk.Post(delegate{if(generation==iconEpoch)request.Image.Source=bitmap;});
        });
    }
}
