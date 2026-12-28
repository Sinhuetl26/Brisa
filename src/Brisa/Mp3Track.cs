using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Brisa
{
    // Only called on a private, validated stage file before Publish.
    internal static class Mp3Track
    {
        static int Size(byte[] bytes, int offset, int bits)
        {
            long n = 0;
            for (int i = 0; i < 4; i++)
            {
                int value = bytes[offset+i];
                if (value >= (1 << bits)) throw new InvalidDataException("ID3");
                n = (n << bits) | (uint)value;
            }
            if (n > Int32.MaxValue) throw new InvalidDataException("ID3");
            return (int)n;
        }

        public static void WriteStaged(string path, int index, int total, CancellationToken token)
        {
            if (index <= 0) return;
            string text = index.ToString(CultureInfo.InvariantCulture);
            if (total >= index) text += "/" + total.ToString(CultureInfo.InvariantCulture);
            var value = Encoding.ASCII.GetBytes(text);
            DateTime modified = File.GetLastWriteTimeUtc(path);
            string temp = path + ".id3";
            using (var input = new BinaryReader(File.OpenRead(path)))
            using (var output = new BinaryWriter(File.Open(temp, FileMode.CreateNew, FileAccess.Write)))
            using (var frames = new MemoryStream())
            {
                var header = input.ReadBytes(10);
                if (header.Length != 10) throw new InvalidDataException("MP3");
                if (Encoding.ASCII.GetString(header,0,3) == "ID3")
                {
                    // Preserve unrelated frames byte for byte. Reject unsupported
                    // tag layouts rather than discarding extended headers or flags.
                    if ((header[3] != 3 && header[3] != 4) || header[5] != 0)
                        throw new InvalidDataException("ID3v2." + header[3] + " flags " + header[5]);
                    int length = Size(header,6,7);
                    if (length > 32*1024*1024 || length >= input.BaseStream.Length-10)
                        throw new InvalidDataException("ID3");
                    var data = input.ReadBytes(length);
                    int p = 0;
                    while (p < length && data[p] != 0)
                    {
                        if (length-p < 10) throw new InvalidDataException("ID3");
                        int size = Size(data,p+4,header[3] == 4 ? 7 : 8);
                        if (size > length-p-10) throw new InvalidDataException("ID3");
                        if (Encoding.ASCII.GetString(data,p,4) != "TRCK")
                            frames.Write(data,p,size+10);
                        p += size+10;
                    }
                    for (; p < length; p++) if (data[p] != 0) throw new InvalidDataException("ID3");
                }
                else
                {
                    input.BaseStream.Position = 0;
                    header = new byte[] {73,68,51,3,0,0,0,0,0,0};
                }
                // ASCII digits fit both v2.3 and v2.4 single-byte frame sizes.
                int count = (int)frames.Length + 11 + value.Length;
                for (int i=9; i>=6; i--, count >>= 7) header[i]=(byte)(count & 127);
                output.Write(header);
                frames.WriteTo(output.BaseStream);
                output.Write(Encoding.ASCII.GetBytes("TRCK"));
                output.Write(new byte[] {0,0,0,(byte)(1+value.Length),0,0,0});
                output.Write(value);
                var buffer = new byte[81920];
                int read;
                while ((read = input.Read(buffer,0,buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(buffer,0,read);
                }
            }
            token.ThrowIfCancellationRequested();
            File.SetLastWriteTimeUtc(temp,modified);
            File.Replace(temp,path,null);
        }
    }
}
