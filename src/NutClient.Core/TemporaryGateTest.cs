using System.Security.Cryptography;
namespace NutClient.Core;
// Temporary: proves that CodeQL blocks. Removed before merging.
public static class TemporaryGateTest
{
    public static byte[] Encrypt(byte[] key, byte[] data)
    {
        using var des = DES.Create();
        des.Mode = CipherMode.ECB;
        des.Key = key;
        using var encryptor = des.CreateEncryptor();
        return encryptor.TransformFinalBlock(data, 0, data.Length);
    }
}
