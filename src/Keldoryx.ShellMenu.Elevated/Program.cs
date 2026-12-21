// Keldoryx.ShellMenu.Elevated
// Yalnızca Keldoryx.ShellMenu.App tarafından, yönetici gerektiren bir işlem için UAC ile başlatılır.
// İzin verilen işlemler beyaz listeyle sınırlıdır (Ops.All); istek dosyası özeti komut satırıyla doğrulanır.
// --trust-cert / --untrust-cert: yalnızca Keldoryx imza sertifikasını (sabit parmak izi) TrustedPeople'a ekler/kaldırır.
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Registration;

return CertificateTrustHost.IsRequested(args) ? CertificateTrustHost.Run(args) : ElevatedHost.Run(args);
