using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using Facturacion.Application;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.Infrastructure.Firma;

/// <summary>
/// Firma el XML con XMLDSig "enveloped": la firma queda dentro del propio documento,
/// en ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent, como pide SUNAT.
/// </summary>
public sealed class FirmadorXml(X509Certificate2 certificado) : IFirmadorXml
{
    public const string IdFirma = "SignatureSP";

    public XmlFirmado Firmar(string xml)
    {
        // PreserveWhitespace es obligatorio: cualquier cambio de espacios invalida la firma.
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(xml);

        var clave = certificado.GetRSAPrivateKey()
            ?? throw new InvalidOperationException("El certificado no tiene clave privada RSA.");

        var firmado = new SignedXml(doc) { SigningKey = clave };
        firmado.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        firmado.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;

        var referencia = new Reference(uri: "") { DigestMethod = SignedXml.XmlDsigSHA256Url };
        referencia.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        firmado.AddReference(referencia);

        var infoClave = new KeyInfo();
        infoClave.AddClause(new KeyInfoX509Data(certificado));
        firmado.KeyInfo = infoClave;

        firmado.ComputeSignature();
        var firma = firmado.GetXml();
        firma.SetAttribute("Id", IdFirma);

        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("ext", GeneradorXmlUbl.Ext.NamespaceName);
        var contenedor = doc.SelectSingleNode("//ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent", ns)
            ?? throw new InvalidOperationException("El XML no tiene el nodo ext:ExtensionContent para la firma.");
        contenedor.AppendChild(doc.ImportNode(firma, deep: true));

        var hash = Convert.ToBase64String(referencia.DigestValue!);
        return new XmlFirmado(ADeclaracionUtf8(doc), hash);
    }

    private static string ADeclaracionUtf8(XmlDocument doc)
    {
        using var ms = new MemoryStream();
        using (var writer = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
            doc.Save(writer);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>
    /// Certificado autofirmado para desarrollo y pruebas. SUNAT en producción exige
    /// un certificado digital emitido por una entidad acreditada.
    /// </summary>
    public static X509Certificate2 CrearCertificadoDePrueba(string ruc)
    {
        using var rsa = RSA.Create(2048);
        var solicitud = new CertificateRequest(
            $"CN=CERTIFICADO DE PRUEBA {ruc}, O=FACTURACION DEMO, C=PE",
            rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = solicitud.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        // Se reexporta para que la clave privada sea utilizable en todas las plataformas.
        return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), password: null,
            X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet);
    }
}
