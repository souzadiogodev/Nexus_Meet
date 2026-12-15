# NexusMeet.App

Interface WinForms e composição do app (Host + DI + configuração + Serilog).

- `Program.cs`: instância única (RN04), host com a fila em segundo plano, log em `%LOCALAPPDATA%\NexusMeet\logs`.
- `FrmPrincipal.cs`: nova reunião (cliente, título, consentimento RN02), Gravar/Parar com níveis, lista com status,
  abrir transcrição/pasta, reprocessar (UC05), excluir (RN22) e ícone na bandeja. Gravações com menos de 10 s são descartadas (RN08).
- `appsettings.json`: `PastaRaiz` vazia usa `Documentos/NexusMeet`; o caminho do modelo é relativo à pasta do executável.
  Qualquer opção pode ser passada na linha de comando, ex.: `--NexusMeet:PastaRaiz=D:/Reunioes`.

Regras da tela: o botão Gravar só libera depois da recuperação da fila; reuniões em gravação ou transcrição não podem ser reprocessadas nem excluídas.
