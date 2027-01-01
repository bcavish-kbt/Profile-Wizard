using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Threading;
namespace ProfileWizard
{
    internal sealed class ArchiveCaptureException : IOException
    {
        internal ArchiveCaptureException(string message,Exception inner):base(message,inner){BeforeEntry=inner!=null&&inner.Data.Contains(BeforeEntryKey);}
        // True when the source failed to open before its archive entry started: the archive is still intact,
        // so an optional file (machine items) can be skipped and the backup can go on.
        internal readonly bool BeforeEntry;
        internal const string BeforeEntryKey="ProfileWizard.SourceNotOpened";
    }
    internal static class NativeCodec
    {
#if CODEC_ZSTD
        static string selected="zstd";
#else
        static string selected="zip";
#endif
        internal static string Selected { get { return selected; } }
        internal static void SelectEngine(string kind)
        {
            // Backups always use Zstd. LZ4 was removed from the app in 1.0.
            if(kind!="zstd")throw new ArgumentException("Backups use Zstd.","kind");
            selected=kind;
        }
        // .NET Framework writes the console input encoding's preamble into a child's redirected
        // stdin. When that encoding is UTF-8 with BOM (console/system code page 65001, e.g. the
        // Windows "Beta: Use Unicode UTF-8" setting), EF BB BF corrupts binary codec streams
        // ("unsupported format"). Switch to the same code page without a preamble first.
        static readonly object encodingGate=new object();
        internal static void PreventStdinPreamble(){
            lock(encodingGate){try{if(Console.InputEncoding.GetPreamble().Length>0)Console.InputEncoding=new System.Text.UTF8Encoding(false);}catch(IOException){}catch(ArgumentException){}catch(System.Security.SecurityException){}}
        }
        internal static string Extension(string kind){return kind=="zstd"?".pwzst":".zip";}
        // An LZ4 stream is still recognized, only to explain why it can't be opened.
        internal const string LegacyLz4Message="This backup was made with the LZ4 engine by an older Profile Wizard (before v0.96). Profile Wizard 1.0 opens Zstd, ZIP and password-protected backups only. Restore this one with the older version that made it.";
        internal static string Kind(string path){if(!File.Exists(Migration.Fs(path)))return null;using(var input=File.OpenRead(Migration.Fs(path))){var b=new byte[4];if(input.Read(b,0,4)!=4)return null;if(b[0]==0x28&&b[1]==0xb5&&b[2]==0x2f&&b[3]==0xfd)return "zstd";if(b[0]==4&&b[1]==0x22&&b[2]==0x4d&&b[3]==0x18)return "lz4";return null;}}
        internal static string Tool(string kind){if(kind=="lz4")throw new IOException(LegacyLz4Message);if(kind!="zstd")throw new IOException("Unknown test engine.");string path=PortableToolBundle.Resolve(AppDomain.CurrentDomain.BaseDirectory,"engines\\"+kind+".exe");if(!Environment.Is64BitOperatingSystem)throw new IOException("Native engine test builds require 64-bit Windows.");if(!File.Exists(path))throw new IOException("Keep ProfileWizard.pwtools (or the engines folder) beside ProfileWizard.exe. Missing: "+kind+".exe");Migration.EnsureNoLinks(path,path);string expected=kind=="zstd"?"9bcb7c177aeac2cac5855683281af2dad59485bb45a43bea1e7716684ae2b408":"70dbd4182085e48f7139fe94faf1ad90afcf636077a5156bb856f7b9d60db423";if(Migration.Hash(path)!=expected)throw new IOException("Test engine does not match its pinned official binary: "+kind);return path;}
        internal static DecryptedPackage Decode(string input,string kind,Action<string> log,ProgressTracker progress)
        {
            var lease=new DecryptedPackage();try{long length=new FileInfo(Migration.Fs(input)).Length;if(progress!=null)progress.Stage("Decoding "+kind.ToUpperInvariant()+" backup",length);log("Decoding "+kind+" stream into private temporary ZIP storage; this prototype requires temporary space for the expanded ZIP.");using(var source=File.OpenRead(Migration.Fs(input)))using(var pipe=new CodecWriter(lease.Path,kind,progress,true)){byte[] buffer=new byte[1048576];int n;while((n=source.Read(buffer,0,buffer.Length))>0){if(progress!=null)progress.CheckCancellation();pipe.Write(buffer,0,n);if(progress!=null)progress.Add(n);}pipe.Finish();}return lease;}catch{lease.Dispose();throw;}
        }
    }
    // Decode to a pipe instead of a profile-sized intermediate ZIP. Only the consumer
    // writes files. Both the feeder and child are drained or stopped before disposal.
    internal sealed class NativeDecodeStream:Stream
    {
        // Test hook only (simulates a slow USB/network backup source in benchmarks); never set by the application.
        internal static long TestSourceBytesPerSecond;
        readonly Process process;readonly Task feeder;readonly Task<string> errors;readonly Timer cancellation;readonly ProgressTracker progress;readonly long limit;long consumed;bool ended,disposed;
        internal NativeDecodeStream(string path,string kind,long maximum,ProgressTracker tracker,Func<Stream> open=null)
        {
            progress=tracker;limit=maximum;if(progress!=null)progress.CheckCancellation();string tool=NativeCodec.Tool(kind);
            process=new Process {StartInfo=new ProcessStartInfo(tool,"-d -c -q"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(tool)}};
            try{NativeCodec.PreventStdinPreamble();process.Start();errors=process.StandardError.ReadToEndAsync();feeder=Task.Run(delegate{try{using(var source=open!=null?open():new FileStream(Migration.Fs(path),FileMode.Open,FileAccess.Read,FileShare.Read,1048576,FileOptions.SequentialScan)){byte[] buffer=new byte[1048576];int count;long fed=0;var paced=Stopwatch.StartNew();while((count=source.Read(buffer,0,buffer.Length))>0){if(progress!=null)progress.CheckCancellation();process.StandardInput.BaseStream.Write(buffer,0,count);fed+=count;if(TestSourceBytesPerSecond>0){long due=fed*1000/TestSourceBytesPerSecond-paced.ElapsedMilliseconds;if(due>0)Thread.Sleep((int)due);}}}process.StandardInput.Close();}catch{Kill();throw;}});
                if(progress!=null)cancellation=new Timer(delegate{if(progress.CancellationRequested)Kill();},null,100,100);
            }catch{Kill();process.Dispose();throw;}
        }
        void Kill(){try{if(!process.HasExited)process.Kill();}catch{}}
        public override int Read(byte[] buffer,int offset,int count)
        {
            if(progress!=null)progress.CheckCancellation();int read=process.StandardOutput.BaseStream.Read(buffer,offset,count);consumed=checked(consumed+read);if(consumed>limit)throw new IOException("Decoded ZIP exceeds its bounded manifest size.");
            if(read==0&&!ended){ended=true;while(!process.WaitForExit(100)){if(progress!=null)progress.CheckCancellation();}try{feeder.GetAwaiter().GetResult();}catch(Exception ex){if(progress!=null)progress.CheckCancellation();throw new IOException("Native decoder input failed: "+ex.GetBaseException().Message,ex);}string error=errors.GetAwaiter().GetResult();if(progress!=null)progress.CheckCancellation();if(process.ExitCode!=0)throw new IOException("Native decoder failed: "+error);}
            return read;
        }
        protected override void Dispose(bool disposing){if(disposing&&!disposed){disposed=true;if(cancellation!=null)cancellation.Dispose();if(!ended)Kill();try{if(feeder!=null)feeder.GetAwaiter().GetResult();}catch{}process.Dispose();}base.Dispose(disposing);}
        public override bool CanRead{get{return !disposed;}}public override bool CanWrite{get{return false;}}public override bool CanSeek{get{return false;}}public override long Length{get{throw new NotSupportedException();}}public override long Position{get{return consumed;}set{throw new NotSupportedException();}}public override void Flush(){}public override void Write(byte[] b,int o,int c){throw new NotSupportedException();}public override long Seek(long o,SeekOrigin s){throw new NotSupportedException();}public override void SetLength(long n){throw new NotSupportedException();}
    }
    // Compression consumes a streaming ZIP through stdin; stdout is drained concurrently.
    // No shell, installer, or process-wide environment changes are used.
    internal sealed class CodecWriter:Stream
    {
        readonly Process process;readonly Stream output;readonly Task pump;readonly Task<string> errors;readonly ProgressTracker progress;readonly Timer cancellation;Stream input;bool finished,disposed;long position;
        // With a password the compressed bytes are encrypted on their way to the file, so no unencrypted archive is ever written.
        internal CodecWriter(string path,string kind,ProgressTracker tracker,bool decode=false,string password=null)
        {
            progress=tracker;if(progress!=null)progress.CheckCancellation();string tool=NativeCodec.Tool(kind);
            // Level 3: about 12% smaller than level 1 on program files, and still far faster than the drives it writes to.
            string args=decode?"-d -c -q":"-3 -T"+WorkerPolicy.Count+" -c -q --check";
            long budget=decode?Math.Max(0,new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace-536870912):Int64.MaxValue;
            process=new Process {StartInfo=new ProcessStartInfo(tool,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(tool)}};
            output=password!=null?(Stream)new PackageSecurity.EncryptingWriter(path,password):new FileStream(Migration.Fs(path),FileMode.CreateNew,FileAccess.Write,FileShare.None,1048576,FileOptions.SequentialScan);
            try{NativeCodec.PreventStdinPreamble();process.Start();input=new BufferedStream(process.StandardInput.BaseStream,1048576);errors=process.StandardError.ReadToEndAsync();pump=Task.Run(delegate{try{byte[] buffer=new byte[1048576];int n;long count=0;while((n=process.StandardOutput.BaseStream.Read(buffer,0,buffer.Length))>0){count=checked(count+n);if(count>budget)throw new IOException("Not enough temporary space for the expanded test archive; restore stopped.");try{output.Write(buffer,0,n);}catch(IOException ex){throw new IOException("Archive destination write failed: "+path+". "+ex.Message,ex);}}}catch{Kill();throw;}});if(progress!=null)cancellation=new Timer(delegate{try{progress.CheckCancellation();}catch(OperationCanceledException){Kill();}},null,100,100);}catch{output.Dispose();process.Dispose();throw;}
        }
        void Kill(){try{if(!process.HasExited)process.Kill();}catch{}}
        // The trailer (contents index) follows the compressed data, before an encrypted file is sealed.
        internal void Finish(byte[] trailer=null)
        {
            if(finished)return;try{input.Flush();process.StandardInput.Close();while(!process.WaitForExit(100)){if(progress!=null)progress.CheckCancellation();if(pump.IsFaulted)throw pump.Exception.GetBaseException();}pump.GetAwaiter().GetResult();string error=errors.GetAwaiter().GetResult();if(process.ExitCode!=0)throw new IOException("Native compression engine exited "+process.ExitCode+": "+error);if(progress!=null)progress.CheckCancellation();if(trailer!=null)output.Write(trailer,0,trailer.Length);var sealing=output as PackageSecurity.EncryptingWriter;if(sealing!=null)sealing.Finish();else ((FileStream)output).Flush(true);finished=true;}catch{Kill();if(progress!=null)progress.CheckCancellation();if(pump.IsFaulted)throw new IOException("Native engine output failed: "+pump.Exception.GetBaseException().Message,pump.Exception.GetBaseException());throw;}
        }
        public override void Write(byte[] buffer,int offset,int count){if(progress!=null)progress.CheckCancellation();if(pump.IsFaulted)throw new IOException("Native engine output failed: "+pump.Exception.GetBaseException().Message,pump.Exception.GetBaseException());try{input.Write(buffer,offset,count);position=checked(position+count);}catch{if(progress!=null)progress.CheckCancellation();if(pump.IsFaulted)throw new IOException("Native engine output failed: "+pump.Exception.GetBaseException().Message,pump.Exception.GetBaseException());throw;}}
        public override void Flush(){input.Flush();}
        protected override void Dispose(bool disposing){if(disposing&&!disposed){disposed=true;if(cancellation!=null)cancellation.Dispose();if(!finished)Kill();try{process.StandardInput.Close();}catch{}try{pump.Wait();}catch{}output.Dispose();process.Dispose();}base.Dispose(disposing);}
        public override bool CanRead{get{return false;}}public override bool CanSeek{get{return false;}}public override bool CanWrite{get{return !disposed;}}public override long Length{get{return position;}}public override long Position{get{return position;}set{throw new NotSupportedException();}}public override int Read(byte[] b,int o,int c){throw new NotSupportedException();}public override long Seek(long o,SeekOrigin s){throw new NotSupportedException();}public override void SetLength(long l){throw new NotSupportedException();}
    }
}
