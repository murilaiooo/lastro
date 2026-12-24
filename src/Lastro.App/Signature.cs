using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Lastro.App;

/// <summary>Assinatura digital de um programa baixado, conferida pelo próprio Windows, inclusive se o certificado foi cancelado.</summary>
internal static class Signature
{
    /// <param name="held">O arquivo já aberto, sem permitir escrita: o que é conferido é o que vai rodar.</param>
    public static bool By(FileStream held, string file, string company)
    {
        var f = new FileInfoW { Size = Marshal.SizeOf<FileInfoW>(), Path = file, Handle = held.SafeFileHandle.DangerousGetHandle() }; var pf = Marshal.AllocHGlobal(f.Size);
        try
        {
            Marshal.StructureToPtr(f, pf, false);
            var d = new TrustData { Size = Marshal.SizeOf<TrustData>(), Ui = 2, Revocation = 1, Choice = 1, File = pf, Action = 0, Flags = 0x80 };
            var g = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            if (WinVerifyTrust(-1, ref g, ref d) != 0) return false;
        }
        finally { Marshal.DestroyStructure<FileInfoW>(pf); Marshal.FreeHGlobal(pf); GC.KeepAlive(held); }
        try
        {
#pragma warning disable SYSLIB0057 // não há substituto que leia o assinante de um programa
            using var c = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            return c.SubjectName.EnumerateRelativeDistinguishedNames().Any(n => n.GetSingleElementType().Value == "2.5.4.10" && n.GetSingleElementValue() == company);
        }
        catch (CryptographicException) { return false; }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct FileInfoW { public int Size; [MarshalAs(UnmanagedType.LPWStr)] public string Path; public nint Handle, Known; }
    [StructLayout(LayoutKind.Sequential)] private struct TrustData { public int Size; public nint Policy, Sip; public int Ui, Revocation, Choice; public nint File; public int Action; public nint State, Url; public int Flags, Context; public nint Signing; }
    [DllImport("wintrust")] private static extern int WinVerifyTrust(nint window, ref Guid action, ref TrustData data);
}
