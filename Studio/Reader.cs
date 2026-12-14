using System;
using System.IO;
using System.Drawing;
using System.Threading.Tasks;
using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;
class Reader {
 static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op){int n=0;while(op.Status==Windows.Foundation.AsyncStatus.Started){if(n++>1000)throw new TimeoutException();System.Threading.Thread.Sleep(5);}return op.GetResults();}
 public static OcrResult Scan(Bitmap image){
 using(var ms=new MemoryStream()){
 image.Save(ms,System.Drawing.Imaging.ImageFormat.Png);
 ms.Position=0;
 using(var input=new InMemoryRandomAccessStream()){
 using(var writer=new DataWriter(input)){writer.WriteBytes(ms.ToArray()); Wait<uint>(writer.StoreAsync());writer.DetachStream();}input.Seek(0);
 var decoder=Wait(BitmapDecoder.CreateAsync(input));
 using(var bmp=Wait(decoder.GetSoftwareBitmapAsync())){
 var engine=OcrEngine.TryCreateFromUserProfileLanguages();
 if(engine==null)throw new IOException("Chýba OCR jazyk vo Windows");
 return Wait(engine.RecognizeAsync(bmp));
 }
 }
 }
 }
}