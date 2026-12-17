using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Builds the standard VERSIONINFO, manifest, and optional icon resources without a Windows SDK dependency.
public static class WizardWin32Resources
{
    static void Align(BinaryWriter w) { while (w.BaseStream.Position % 4 != 0) w.Write((byte)0); }
    static byte[] Unicode(string text) { return Encoding.Unicode.GetBytes(text + "\0"); }
    static byte[] Node(string key, ushort type, byte[] value, ushort valueLength, params byte[][] children)
    {
        using (var stream = new MemoryStream()) using (var w = new BinaryWriter(stream))
        {
            w.Write((ushort)0); w.Write(valueLength); w.Write(type); w.Write(Unicode(key)); Align(w);
            if (value != null) w.Write(value);
            foreach (var child in children) { Align(w); w.Write(child); }
            long length = stream.Length; if (length > ushort.MaxValue) throw new InvalidDataException("Version resource too large.");
            stream.Position = 0; w.Write((ushort)length); return stream.ToArray();
        }
    }
    static byte[] Text(string key, string value) { return Node(key, 1, Unicode(value), checked((ushort)(value.Length + 1))); }
    static void Entry(BinaryWriter w, ushort type, ushort name, byte[] data, ushort language)
    {
        Align(w); w.Write((uint)data.Length); w.Write((uint)32);
        w.Write((ushort)0xffff); w.Write(type); w.Write((ushort)0xffff); w.Write(name);
        w.Write((uint)0); w.Write((ushort)0x30); w.Write(language); w.Write((uint)0); w.Write((uint)0); w.Write(data); Align(w);
    }
    public static void Write(string output, string versionText, string manifest, string icon)
    {
        var v = new Version(versionText);
        byte[] fixedInfo;
        using (var s = new MemoryStream()) using (var w = new BinaryWriter(s))
        {
            uint ms = ((uint)v.Major << 16) | (uint)v.Minor, ls = ((uint)v.Build << 16) | (uint)v.Revision;
            foreach (uint n in new uint[] { 0xFEEF04BD, 0x10000, ms, ls, ms, ls, 0x3f, 0, 0x40004, 1, 0, 0, 0 }) w.Write(n);
            fixedInfo = s.ToArray();
        }
        var strings = Node("040904b0", 1, null, 0,
            Text("CompanyName", "Killer Bee Technology"), Text("FileDescription", "Profile Wizard"), Text("ProductName", "Profile Wizard"),
            Text("FileVersion", versionText), Text("ProductVersion", versionText), Text("OriginalFilename", "ProfileWizard.exe"), Text("InternalName", "ProfileWizard"),
            Text("LegalCopyright", "Copyright © 2026 Killer Bee Technology"), Text("Comments", "Author: Brennen Cavish"), Text("Author", "Brennen Cavish"));
        var translation = Node("Translation", 0, new byte[] { 9, 4, 0xb0, 4 }, 4);
        var version = Node("VS_VERSION_INFO", 0, fixedInfo, 52, Node("StringFileInfo", 1, null, 0, strings), Node("VarFileInfo", 1, null, 0, translation));
        using (var w = new BinaryWriter(File.Create(output)))
        {
            Entry(w, 0, 0, new byte[0], 0);
            Entry(w, 16, 1, version, 0x409);
            Entry(w, 24, 1, File.ReadAllBytes(manifest), 0x409);
            if (!String.IsNullOrEmpty(icon)) AddIcon(w, icon);
        }
    }
    static void AddIcon(BinaryWriter output, string path)
    {
        using (var file = new BinaryReader(File.OpenRead(path)))
        using (var groupStream = new MemoryStream()) using (var group = new BinaryWriter(groupStream))
        {
            if (file.ReadUInt16() != 0 || file.ReadUInt16() != 1) throw new InvalidDataException("Invalid ICO file.");
            ushort count = file.ReadUInt16(); group.Write((ushort)0); group.Write((ushort)1); group.Write(count);
            for (ushort i = 0; i < count; i++)
            {
                file.BaseStream.Position = 6 + 16 * i;
                byte[] first = file.ReadBytes(8); uint size = file.ReadUInt32(), offset = file.ReadUInt32();
                file.BaseStream.Position = offset; byte[] image = file.ReadBytes(checked((int)size));
                if (image.Length != size) throw new InvalidDataException("Truncated ICO file.");
                Entry(output, 3, (ushort)(i + 1), image, 0x409);
                group.Write(first); group.Write(size); group.Write((ushort)(i + 1));
            }
            Entry(output, 14, 1, groupStream.ToArray(), 0x409);
        }
    }
}
