using System.IO;
using System.Text;

namespace Studio;

internal static class AtomicExport {
    // A failure to encode, write or flush must leave the previous copy untouched.
    internal static void WriteText(string filename,string content){
        string path=Path.GetFullPath(filename);
        string temp=Path.Combine(Path.GetDirectoryName(path),"."+Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                using(var writer=new StreamWriter(file,new UTF8Encoding(true,true),8192,true))writer.Write(content);
                file.Flush(true);
            }
            File.Move(temp,path,true);
        }finally{
            try{File.Delete(temp);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
    }
}
