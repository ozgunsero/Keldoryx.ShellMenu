// Keldoryx.ShellMenu.Elevated
// Yalnızca Keldoryx.ShellMenu.App tarafından, yönetici gerektiren bir işlem için UAC ile başlatılır.
// İzin verilen işlemler beyaz listeyle sınırlıdır (Ops.All); istek dosyası özeti komut satırıyla doğrulanır.
using Keldoryx.ShellMenu.Core.Operations;

return ElevatedHost.Run(args);
