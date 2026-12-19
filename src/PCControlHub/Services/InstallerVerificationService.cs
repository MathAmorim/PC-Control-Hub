using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace PCControlHub.Services;

public sealed record InstallerVerificationResult(
    bool IsValid,
    string Message,
    string? ComputedSha256 = null,
    string? PublisherSubject = null);

/// <summary>
/// Verifica integridade (SHA-256) e autenticidade (Authenticode / publicador) de instaladores baixados.
/// </summary>
public static class InstallerVerificationService
{
    public const string DefaultExpectedPublisher = "MathAmorim";

    private const uint TrustENoSignature = 0x800B0100;
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdSaferFlag = 0x00000100;
    private static readonly Guid ActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public static string? ParseExpectedSha256(string? checksumsContent, string assetFileName)
    {
        if (string.IsNullOrWhiteSpace(checksumsContent) || string.IsNullOrWhiteSpace(assetFileName))
            return null;

        string targetName = Path.GetFileName(assetFileName).Trim();
        foreach (string rawLine in checksumsContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length < 66 || line.StartsWith('#'))
                continue;

            int firstSpace = line.IndexOfAny(new[] { ' ', '\t' });
            if (firstSpace != 64)
                continue;

            string hash = line[..64];
            if (!IsHexString(hash))
                continue;

            string filePart = line[(firstSpace + 1)..].Trim().TrimStart('*');
            string entryFileName = Path.GetFileName(filePart);
            if (string.Equals(entryFileName, targetName, StringComparison.OrdinalIgnoreCase))
                return hash.ToLowerInvariant();
        }

        return null;
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static InstallerVerificationResult VerifyInstaller(
        string filePath,
        string assetFileName,
        string? checksumsContent,
        string? expectedPublisher = DefaultExpectedPublisher,
        bool requireSignature = false)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new InstallerVerificationResult(false, "Arquivo do instalador não encontrado para verificação.");

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length == 0)
            return new InstallerVerificationResult(false, "O arquivo baixado está vazio ou incompleto.");

        string? expectedHash = ParseExpectedSha256(checksumsContent, assetFileName);
        if (string.IsNullOrWhiteSpace(expectedHash))
            return new InstallerVerificationResult(false, "Hash SHA-256 esperado não encontrado no manifesto da release. Execução bloqueada por segurança.");

        string actualHash = ComputeFileSha256(filePath);
        byte[] expectedBytes = Encoding.ASCII.GetBytes(expectedHash);
        byte[] actualBytes = Encoding.ASCII.GetBytes(actualHash);
        if (expectedBytes.Length != actualBytes.Length || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            return new InstallerVerificationResult(
                false,
                "A verificação de integridade (SHA-256) falhou: o instalador baixado não corresponde ao arquivo publicado.",
                ComputedSha256: actualHash);
        }

        var sigResult = VerifyAuthenticodeSignature(filePath, expectedPublisher, requireSignature);
        if (!sigResult.IsValid)
            return sigResult with { ComputedSha256 = actualHash };

        return new InstallerVerificationResult(
            true,
            sigResult.PublisherSubject != null
                ? $"Integridade SHA-256 e assinatura Authenticode validadas ({sigResult.PublisherSubject})."
                : "Integridade SHA-256 validada com sucesso.",
            ComputedSha256: actualHash,
            PublisherSubject: sigResult.PublisherSubject);
    }

    public static InstallerVerificationResult VerifyAuthenticodeSignature(
        string filePath,
        string? expectedPublisher = DefaultExpectedPublisher,
        bool requireSignature = false)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new InstallerVerificationResult(false, "Arquivo não encontrado para verificação de assinatura.");

        uint status = InvokeWinVerifyTrust(filePath);
        if (status == 0)
        {
            string? subject = TryReadSignerSubject(filePath);
            if (!string.IsNullOrWhiteSpace(expectedPublisher)
                && (string.IsNullOrWhiteSpace(subject) || !subject.Contains(expectedPublisher, StringComparison.OrdinalIgnoreCase)))
            {
                return new InstallerVerificationResult(
                    false,
                    $"O publicador da assinatura digital não corresponde ao esperado ({expectedPublisher}).",
                    PublisherSubject: subject);
            }

            return new InstallerVerificationResult(true, "Assinatura digital válida.", PublisherSubject: subject);
        }

        if (status == TrustENoSignature && !requireSignature)
            return new InstallerVerificationResult(true, "Artefato sem assinatura Authenticode (validado por SHA-256).");

        if (status == TrustENoSignature)
            return new InstallerVerificationResult(false, "O instalador não possui assinatura digital Authenticode válida.");

        return new InstallerVerificationResult(
            false,
            $"A assinatura digital Authenticode do instalador é inválida ou foi adulterada (0x{status:X8}).");
    }

    private static string? TryReadSignerSubject(string filePath)
    {
        try
        {
#pragma warning disable SYSLIB0057
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(filePath));
#pragma warning restore SYSLIB0057
            return cert.Subject;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsHexString(string value)
    {
        foreach (char c in value)
        {
            bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!isHex) return false;
        }
        return true;
    }

    private static uint InvokeWinVerifyTrust(string filePath)
    {
        IntPtr filePathPtr = IntPtr.Zero;
        IntPtr fileInfoPtr = IntPtr.Zero;

        try
        {
            filePathPtr = Marshal.StringToCoTaskMemUni(filePath);
            var fileInfo = new WinTrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = filePathPtr,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };

            fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            var trustData = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeNone,
                dwUnionChoice = WtdChoiceFile,
                pFile = fileInfoPtr,
                dwStateAction = WtdStateActionVerify,
                dwProvFlags = WtdSaferFlag
            };

            Guid action = ActionGenericVerifyV2;
            uint result = WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);

            trustData.dwStateAction = WtdStateActionClose;
            _ = WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);

            return result;
        }
        finally
        {
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fileInfoPtr);
            if (filePathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(filePathPtr);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(
        IntPtr hwnd,
        ref Guid pgActionID,
        ref WinTrustData pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
