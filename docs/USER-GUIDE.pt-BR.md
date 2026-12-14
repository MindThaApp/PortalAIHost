# Portal AI Host: guia do usuário

O Portal AI Host executa um modelo de IA no seu PC e o compartilha com seus apps do Portal. Suas perguntas e arquivos
ficam nas suas próprias máquinas. Este guia explica cada parte do app, o que cada configuração faz e o que fazer quando algo dá errado.

Os lugares onde deve haver uma imagem ficam marcados como `[screenshot: ...]`.

## O que a versão da Store inclui

- Baixar e executar modelos de conversa e de texto no seu PC, com um orçamento de memória e definição de onde eles ficam (placa de vídeo, memória ou processador).
- Compartilhá-los com os aplicativos do Portal neste PC, com uma solicitação de permissão para cada aplicativo.
- Uma aba HomeLab que verifica se seus servidores e dispositivos domésticos respondem, e uma página Aplicativos para os aplicativos companheiros do Portal.
- Parear outros dispositivos na sua rede doméstica e usar os modelos deste PC em um notebook.
- Página Dispositivos: pausar um dispositivo, limites diários, horas silenciosas, quais modelos cada um pode usar, modo de jogos.
- Dois modelos ao mesmo tempo para um dispositivo confiável.
- Notificações, relatórios de falhas (ativados por padrão, podem ser desativados) e seus dados guardados nas suas próprias máquinas.

- Criar imagens e vídeos, saída em MP4 e junção de clipes, e ampliação de vídeo, em PCs com Intel e AMD (x64).
- Vozes: fala em texto, respostas faladas e uma nova voz criada a partir de uma gravação curta, somente quando a pessoa que fala concordou.
  As vozes exigem um PC com Intel ou AMD (x64).
- A chave de acesso do relay (seção 13), agora que o serviço de relay foi atualizado.

**Ainda não disponível em PCs com Arm:** criação de imagens e vídeos, ferramentas de vídeo e vozes. Modelos de conversa e compartilhamento funcionam como em qualquer PC.
Som em vídeos MP4 usa o codificador de áudio que vem com o Windows; se o seu PC não o tiver, adicione o Windows Media
Feature Pack em Configurações > Sistema > Recursos opcionais.

**Pesquisar bibliotecas de fotos por significado:** os aplicativos que usam o Host podem pedir a ele que descreva imagens e palavras em um espaço compartilhado, então uma biblioteca de fotos pode ser pesquisada pelo que aparece nelas, em muitos idiomas. Isso acontece só neste PC e exige um PC com Intel ou AMD (x64).

## Conteúdo

1. [Início rápido](#1-início-rápido)
2. [Requisitos do sistema, instalação, atualização e desinstalação](#2-requisitos-do-sistema-instalação-atualização-e-desinstalação)
3. [Se orientando no app](#3-se-orientando-no-app)
4. [Modelos](#4-modelos)
5. [Aplicativos e permissões](#5-aplicativos-e-permissões)
6. [Testar](#6-testar)
7. [Configurações de desempenho](#7-configurações-de-desempenho)
8. [Notificações](#8-notificações)
9. [Permitindo que outros dispositivos usem este PC](#9-permitindo-que-outros-dispositivos-usem-este-pc)
10. [Dispositivos neste PC](#10-dispositivos-neste-pc)
11. [Controle de modelo e dois modelos ao mesmo tempo](#11-controle-de-modelo-e-dois-modelos-ao-mesmo-tempo)
12. [Usar seu PC doméstico em um notebook (modo cliente)](#12-usar-seu-pc-doméstico-em-um-notebook-modo-cliente)
13. [Fora de casa: o relay e a chave de acesso do relay](#13-fora-de-casa-o-relay-e-a-chave-de-acesso-do-relay)
14. [Privacidade e relatórios de falha](#14-privacidade-e-relatórios-de-falha)
15. [Onde seus dados ficam salvos, backup e remoção](#15-onde-seus-dados-ficam-salvos-backup-e-remoção)
16. [Atalhos de teclado](#16-atalhos-de-teclado)
17. [Solução de problemas e perguntas frequentes](#17-solução-de-problemas-e-perguntas-frequentes)
18. [Vem por aí](#18-vem-por-aí)
19. [Suporte](#19-suporte)

---

## 1. Início rápido

1. Instale o Portal AI Host na Microsoft Store e abra-o.
2. A janela de boas-vindas verifica o seu PC (memória, placa de vídeo, espaço livre em disco) e recomenda um modelo. Escolha **Começar com as configurações recomendadas** ou **Baixar** para escolher o modelo você mesmo. **Escolher depois** pula essa etapa.
3. Procure o ícone na bandeja, perto do relógio. O Portal AI Host fica lá, esperando em silêncio. Clique nele para ver um status rápido.
4. Abra **Testar** e faça uma pergunta curta para conferir se o modelo funciona.
5. Na primeira vez que um app do Portal quiser usar IA, uma mensagem pede para você permitir ou negar.

[screenshot: a janela de boas-vindas com o modelo recomendado]

Se você estiver em um notebook e preferir usar a IA do seu PC doméstico, escolha **Usar meu PC doméstico** na janela de boas-vindas. Veja a
[seção 12](#12-usar-seu-pc-doméstico-em-um-notebook-modo-cliente).

**Grátis ou pago:** o Portal AI Host é grátis. Você não precisa de conta, login nem compra para usar nenhum recurso deste guia.

---

## 2. Requisitos do sistema, instalação, atualização e desinstalação

### Requisitos

| | Mínimo | Recomendado |
|---|---|---|
| Windows | Windows 11 (21H2, build 22000) ou posterior, x64 ou Arm64 | O mesmo |
| Memória | 8 GB | 16 GB ou mais (32 GB ou mais para os modelos grandes) |
| Gráficos | Nenhum (o modelo roda então no processador, o que é mais lento) | Uma placa de vídeo Vulkan com 8 GB de memória de vídeo ou mais (AMD, NVIDIA ou Intel) |
| Espaço livre em disco | 5 GB | 25 GB |

Cada modelo tem de 2 a 20 GB. PCs com Arm64 rodam o modelo no processador. A conexão com a internet é necessária só para baixar
os modelos e para o relay; depois que um modelo está no seu PC, ele funciona offline.

### Instalar

Instale pela Microsoft Store. Nada mais é necessário: sem Python, sem linha de comando, sem outro software. O mecanismo de IA
faz parte do aplicativo.

### Iniciar com o Windows

**Configurações > Geral > Iniciar com o Windows** (padrão: desativado, exceto pela opção "Iniciar com as configurações
recomendadas" na janela de boas-vindas, que o ativa). Quando está ativado, o Portal AI Host fica esperando na bandeja depois
que você faz login, para que os aplicativos possam usá-lo na hora.
- Se a opção disser que está disponível apenas no aplicativo instalado, você está executando uma cópia de desenvolvimento.
- Se você desativou no Gerenciador de Tarefas (Aplicativos de inicialização), ative de novo lá.
- Se a sua organização define isso, a opção fica bloqueada.

### Atualizar

A Microsoft Store atualiza o aplicativo. Depois de uma atualização, **Novidades** abre uma vez. Você pode abri-lo de novo
no menu do aplicativo. Os modelos continuam onde estão entre as atualizações.

### Desinstalar

Remova o aplicativo em **Configurações do Windows > Aplicativos**. Os modelos que estão na pasta padrão ficam guardados nos
dados do próprio aplicativo e são removidos junto com ele. Uma pasta de modelos personalizada que você escolheu não é
afetada. Veja a [seção 15](#15-onde-seus-dados-ficam-salvos-backup-e-remoção) antes de desinstalar se quiser guardar alguma coisa.

---

## 3. Se orientando no app

O lado esquerdo lista estas páginas. Quando a janela está estreita, a lista se recolhe atrás do botão de menu.

| Página | Para que serve | Atalho |
|---|---|---|
| Início | Status, o modelo ativo, o uso de memória, o aplicativo usando IA agora | Ctrl+1 |
| Modelos | Baixar, usar e remover modelos. Duas abas: **Modelos** e **Downloads** | Ctrl+2 |
| Dispositivos e aplicativos | Permitir ou remover aplicativos do Portal, pausá-los, definir prioridade | Ctrl+3 |
| Dispositivos deste PC | Os notebooks e celulares emparelhados com este PC (veja [seção 10](#10-dispositivos-neste-pc)) | Ctrl+4 |
| Testar | Faça uma pergunta curta ao modelo | Ctrl+5 |
| HomeLab | Meus servidores caseiros estão no ar? (veja [HomeLab](#homelab-meus-serviços-de-casa-estão-no-ar)) | |
| Aplicativos | Encontre e abra os aplicativos complementares do Portal que funcionam com o Host | |
| Configurações | Tudo o que dá para configurar | Ctrl+, |
| Sobre | Versão, licenças e comentários | F1 |

O menu do app reúne Configurações, Atalhos de teclado, Novidades e Sobre.

**Aba Downloads.** Os modelos que você está baixando, e os downloads concluídos ou com falha, ficam na aba **Downloads** da
página Modelos, para que Início continue focado no que está em execução. Um pequeno selo na aba mostra quando algo está em andamento.

**Página Aplicativos.** Lista os aplicativos complementares do Portal instalados neste PC, com um botão para abrir cada um, e sugere
os que você ainda não tem. **Atualizar** verifica de novo, e **Restaurar sugestões dispensadas** traz de volta as sugestões que
você fechou.

**Configurações** abre em uma página inicial com cartões de status em tempo real e uma caixa de pesquisa, e depois uma lista curta de tópicos: IA deste PC,
Velocidade e memória, Modelos e armazenamento, Outros dispositivos, Aparência e estilo, Privacidade, Funciona com e Acesso de ferramentas. As opções menos comuns
ficam em **Ajuste fino**, e todo tópico tem um botão **Restaurar padrões**. Os nomes mais antigos usados neste guia correspondem
a estes tópicos: Desempenho fica em Velocidade e memória, Aparência fica em Aparência e estilo, e Geral, Notificações
e as configurações de Sistema são encontradas com a caixa de pesquisa.

**Barra de atualização.** Na versão da Microsoft Store, uma barra no topo avisa quando a Microsoft Store tem uma versão mais nova, com um
botão que abre a página da Store. Feche-a para escondê-la. Nada é baixado ou instalado pelo próprio app.

**Início** mostra se a IA está Pronto, Respondendo, Preparando o modelo, Descansando (o modelo acorda quando um app
pede) ou se ainda não há modelo. **AGORA** mostra qual app está recebendo uma resposta e quantas palavras por segundo,
mais ou menos. Também mostra quanta memória e quanta memória de vídeo o modelo usa, e um botão **Carregar agora** /
**Descarregar agora**. **HOJE** conta as solicitações de cada app. Um cartão de saúde diz "Tudo certo" ou lista o que
precisa de atenção, cada item com uma correção em um clique, como Carregar o modelo, Reiniciar o mecanismo, Verificar
arquivos ou Abrir configurações de desempenho.

[screenshot: página Início enquanto um app está usando o modelo]

O ícone na bandeja abre um pop-up pequeno: modelo, memória, última solicitação e fila, com **Abrir aplicativo** e
**Descarregar modelo**.

[screenshot: o pop-up da bandeja]

Se o programa host não estiver em execução, Início oferece **Iniciar Portal AI Host**. Se ele fechou de forma inesperada
mais de uma vez, uma barra de **Modo de segurança** avisa que ele iniciou com configurações cautelares. Seus apps
continuam funcionando; reinicie o PC se isso continuar acontecendo.

---

## 4. Modelos

Um modelo é a IA que faz o trabalho. **Modelos** (Ctrl+2) lista o que você tem e o que pode adicionar.

### Modelo recomendado

Na primeira execução e na página Início, o app recomenda "o melhor modelo para este PC", com um motivo simples, baseado na sua memória,
na memória de vídeo e no espaço livre em disco. Quando um modelo melhor fica disponível, uma barra mostra **Há um modelo melhor disponível**.
Seu modelo atual continua até que o novo esteja pronto, e você escolhe quando remover o antigo.

### Baixar um modelo

1. Abra **Modelos**. Escolha um modelo em **Modelos que você pode adicionar**.
2. Pressione **Baixar**. Uma barra mostra o progresso e o tempo restante.
3. **Pausar** e **Retomar** a qualquer momento. **Parar** descarta a parte já baixada (após uma confirmação).
4. O host verifica os arquivos baixados antes de usá-los.
5. Quando terminar, pressione **Usar este modelo**.

O progresso de cada download aparece na aba **Downloads** da página Modelos. Os downloads podem ser retomados depois de uma reinicialização
e são verificados arquivo por arquivo. Um download precisa de espaço livre em disco suficiente; se não houver,
a página diz quanto falta e oferece **Alterar pasta em Configurações**. O PC fica acordado enquanto um download está em andamento
(Configurações > Desempenho, ativado por padrão).

[screenshot: Página Modelos com um download em andamento]

Um modelo marcado como "Este pode ser grande demais para este PC" ainda pode ser baixado, mas pode funcionar devagar ou não caber.

### Detalhes, verificar arquivos, baixar novamente, remover

- **Detalhes** mostra para que o modelo é bom, o que levar em conta, a memória de que ele precisa, a licença, quando foi usado pela última vez
  e quanto espaço ocupa.
- **Verificar arquivos** verifica de novo um modelo no disco. Ele nunca apaga nada. Um modelo danificado é marcado como **Danificado**.
- **Baixar novamente** (para um modelo danificado) remove a cópia danificada e baixa o modelo outra vez. Nada mais é apagado.
- **Remover** tira um modelo deste PC após uma confirmação que diz quanto espaço será liberado. Se o modelo estiver em uso, o host
  o descarrega primeiro e pergunta o que usar em seguida. Só os arquivos que o host baixou são apagados.

### Adicionar seu próprio modelo

**Adicionar modelo** permite escolher um arquivo `.gguf`. O host faz uma cópia própria na pasta de modelos. Seu arquivo original
nunca é alterado nem movido. A linha é marcada como **Adicionado por você**, e o host não consegue estimar quanta memória ele precisa, então
experimente e veja. **Remover** nesse modelo apaga só a cópia do host.

### Usar modelos que já existem neste PC (no local, somente leitura)

O Portal AI Host também consegue encontrar modelos `.gguf` que você já tem em outros apps, sem copiá-los:

- **Verificação automática na inicialização:** uma verificação rápida em segundo plano (até 3 segundos) procura, em locais conhecidos, o Ollama, o LM Studio, o cache do Hugging Face, o Jan, o GPT4All, o ComfyUI e todas as pastas que você adicionou. Os modelos encontrados exibem um selo de origem (por exemplo, **Do Ollama** ou **Do LM Studio**).
- **Buscar modelos:** na página **Modelos**, verifica suas unidades em busca de arquivos `.gguf` e `.safetensors` de pelo menos
  100 MB (até 60 segundos, com uma barra de progresso e o botão **Cancelar**). Windows, Program Files, `$Recycle.Bin`, pastas do sistema e marcadores da nuvem do OneDrive são ignorados.
- **Procurar pasta** e **Configurações > Modelos > Outras pastas de modelos:** escolha uma pasta para monitorar em busca de modelos ou veja e remova as pastas monitoradas nas Configurações.
- **Somente leitura e no local:** os arquivos descobertos nunca são copiados, movidos, renomeados, modificados ou excluídos. Formatos não compatíveis
  (como `.safetensors` ou arquivos `.gguf` só de difusão) aparecem esmaecidos, com o motivo em uma dica de ferramenta. Se um arquivo desaparecer do disco, ele é marcado como **Ausente**; escolher **Remover da lista** apenas esquece o caminho.
### LoRAs e presets Rápido (Lightning)

- **Filtro de LoRAs:** em **Modelos**, escolha o marcador de filtro **LoRAs** para ver os adaptadores LoRA. Os arquivos LoRA locais
  (`.safetensors`, `.ckpt`, `.pt`) encontrados nas suas pastas `loras` (Host `<models>\loras` e ComfyUI `models\loras`) são exibidos somente leitura e no local, sem copiar, mover ou modificar os arquivos originais.
- **Correspondência com o modelo base:** cada LoRA registra a família do modelo base a que se destina (por exemplo `SDXL`, `Wan 2.1`, `Wan 2.2`
  ou `Qwen-Image`). As tarefas de geração de imagem e vídeo aceitam até 8 LoRAs com intensidade `0.0`–`2.0` e bloqueiam, com um erro, os pares de modelo base incompatíveis antes de executar.
- **Preset Rápido (Lightning):** os modelos de imagem e vídeo compatíveis exibem uma opção **Rápido (Lightning)** em **Modelos**, e
  as tarefas de imagem/vídeo aceitam `speed_preset: "fast_lightning"`. Usar `speed_preset: "fast_lightning"` define os passos e o CFG
  com os valores documentados do LoRA (4 passos, CFG 1.0, amostrador `euler` para SDXL, Wan 2.1 e Wan 2.2; além do Qwen-Image
  nas versões Personal) e anexa o LoRA Lightning correspondente quando ele é encontrado nas suas pastas `loras`.
- **Licenças Store vs Personal:** entradas de catálogo e presets não comerciais ou com licença indefinida (como o Qwen-Image
  Lightning sob a Qwen Research License) estão disponíveis apenas nas versões Personal e ficam de fora do catálogo da versão Store
  e dos presets Lightning; os arquivos LoRA descobertos localmente continuam visíveis somente leitura.

### Liberar espaço

**Liberar espaço** lista os restos que o próprio app criou: downloads não concluídos (nada está sendo retomado), cópias antigas
deixadas depois de mover seus modelos e modelos que uma verificação encontrou danificados. Você confirma antes que qualquer
coisa seja removida. Os modelos que você usa e os arquivos que você mesmo adicionou nunca aparecem nessa lista. Downloads
não concluídos que ainda podem ser retomados ficam guardados por uma semana.

### Pasta de modelos e como mover seus modelos

**Configurações > Pasta de modelos** define para onde vão os novos downloads. Deixe vazio para usar a pasta padrão; digite
um caminho completo, como `D:\Models`, e pressione Enter. Os modelos já baixados não são movidos nem excluídos. Eles
continuam onde estão e continuam listados. Para movê-los, aceite **Mover meus modelos para lá**. Eles são copiados,
verificados e só então as cópias antigas são removidas. O modelo em uso é descarregado enquanto isso acontece, e
**Cancelar movimentação** deixa tudo exatamente onde estava.

### Orçamento de memória e barras

As barras de **Orçamento de memória** na página Modelos mostram a RAM e a memória de vídeo: quanto os modelos carregados
usam, quanto fica reservado enquanto um modelo carrega e quanto está livre em relação aos seus limites (veja a
[seção 7](#7-configurações-de-desempenho)). Um carregamento que passaria do seu limite de memória é recusado com um motivo claro
antes que qualquer coisa seja interrompida.

[screenshot: as barras de Orçamento de memória com dois modelos carregados]

### Local de execução: placa de vídeo, memória ou somente processador

Onde um modelo é executado é definido em **Configurações > Desempenho > Executar em** (Automático, Placa de vídeo,
Processador). Um modelo que não cabe na placa de vídeo roda em parte no processador (mais devagar). Veja também o local de
execução por modelo na [seção 11](#11-controle-de-modelo-e-dois-modelos-ao-mesmo-tempo), que inclui **Somente processador**.

### Limites e grátis versus pago

- Todos os modelos da lista são gratuitos para uso comercial (licenças Apache 2.0 ou MIT); cada modelo mostra a própria licença.
- Os modelos são baixados das páginas dos desenvolvedores no Hugging Face. O host só aceita uma lista de modelos confiável e assinada.
  Se não conseguir carregar essa lista, uma barra mostra **Lista de modelos indisponível**; os modelos que já estão neste PC continuam funcionando.

### Solução de problemas

- *Nenhum modelo listado para baixar:* verifique sua conexão de internet e pressione **Tentar de novo** em Início.
- *O download para:* pressione **Retomar**; se o espaço livre estiver curto, libere espaço ou mude de pasta.
- *O modelo "pode ser grande demais":* escolha um menor ou reduza a carga em Configurações > Desempenho.

---

## 5. Aplicativos e permissões

Abra **Dispositivos e aplicativos** (Ctrl+3).

- **Aguardando sua resposta:** um aplicativo que pediu para usar a IA aparece aqui e também como um aviso ("Permitir que o
  Voice Portal use a IA neste PC?"). Escolha **Permitir**, **Não permitir** ou **Decidir depois**. O aviso mostra se o
  aplicativo é um Aplicativo Portal verificado, um aplicativo instalado que não é um app do Portal ou não verificado (nesse
  caso, ele informa de onde o app é executado; permita só se você mesmo o iniciou).
- **Aplicativos que podem usar seu host de IA:** cada aplicativo permitido mostra as solicitações de hoje e quando foi usado
  pela última vez.
  - **Pausar** recusa novas solicitações até você retomar; o aplicativo continua com seu acesso.
  - **Prioridade** (Alta, Normal, Baixa) define quem passa na frente quando vários aplicativos pedem ao mesmo tempo. As
    solicitações interativas vêm antes dos trabalhos em lote, e uma solicitação que espera muito tempo sobe na fila, para que
    um app de prioridade baixa nunca fique sem atendimento.
  - **Remover acesso** bloqueia o app até você permitir de novo. **Desfazer** aparece por um instante.

Os aplicativos precisam pedir antes de poder usar o host. O host escuta apenas neste PC, a menos que você ative o
compartilhamento com outros dispositivos (seção 9).

[screenshot: página Dispositivos e aplicativos com um aplicativo aguardando e um aplicativo permitido]

Desenvolvedores: o host oferece uma API local compatível com OpenAI em `http://127.0.0.1:41870` (chat completions com
streaming, embeddings, lista de modelos). Veja `api-v1.md`.

**Onde fica armazenado:** os aplicativos permitidos e seus tokens ficam na pasta de dados do host, protegida para o seu
usuário do Windows. Remover o acesso de um aplicativo remove o token dele.

### Acesso de ferramentas

O acesso de ferramentas permite que um script, um editor ou um programa de linha de comando neste PC use a IA aqui sem
passar por um aplicativo. Ele vem desativado por padrão. Abra **Configurações > Acesso de ferramentas**, ative e escolha
**Criar token**. Confira o nome e os limites (o que o token pode fazer e, se quiser, quando ele deixa de funcionar) e depois
crie-o. O token é mostrado uma única vez, então copie para a ferramenta. Os tokens funcionam só neste PC, nunca a partir de
outros dispositivos. **Revogar** interrompe a ferramenta na hora; o token continua na lista, esmaecido.

### Funciona com

Funciona com permite que este app use os modelos de outros apps que já rodam neste PC, como Ollama, LM Studio ou Jan. Ele vem desativado por padrão. Abra **Configurações > Funciona com**, ative **Usar apps que já tenho** e escolha **Procurar de novo** para ver quais desses apps estão em execução. Escolha **Adicionar** ao lado dos que você quer, ou **Adicionar manualmente** para digitar um endereço como 127.0.0.1:8080. Esses apps funcionam pelo endereço que publicam neste PC, e só endereços deste PC são aceitos. Se um app pedir uma chave de API, cole uma vez: ela fica neste PC, protegida para a sua conta do Windows, e nunca é mostrada de novo. Cada app mostra se está em execução e quantos modelos tem, e o que cada modelo pode fazer é descrito por extenso; quando o app não informa, aparece “Não informado por este app”, e você mesmo pode marcar a capacidade se souber que o modelo tem isso. Depois abra **Dispositivos e aplicativos** e ative **Usar modelos de apps que você executa, como o Ollama** para cada app que você permitir; vem desativado por padrão. **Remover** só remove a conexão, e nada é apagado no outro app. Este app não tem vínculo com esses apps; os nomes deles são usados só para indicar quais apps ele pode usar.

### Editores e apps de chat (MCP), apenas na versão pessoal

A versão pessoal inclui um pequeno programa, `portal-ai-host-mcp.exe`, que permite que editores e apps de chat compatíveis com MCP usem os modelos deste PC. Abra **Configurações > Acesso de ferramentas**. No cartão **Editores e apps de chat (MCP)**, escolha **Criar token para MCP** (ele marca chat e embeddings, e você confere isso antes de o token ser criado) e depois escolha **Copiar configuração** e cole o texto nas configurações de MCP do app. Coloque seu token onde o texto diz “cole seu token de ferramenta aqui”: o texto copiado nunca contém um token. O cartão mostra onde o programa está; quando ele não fica ao lado do app, ele vem com a versão pessoal. O programa só acessa este PC, e **Revogar** em Acesso de ferramentas o interrompe na hora.

---

## 6. Testar

**Testar** (Ctrl+4) verifica se o modelo está funcionando. Digite uma pergunta curta e pressione **Perguntar** (ou Ctrl+Enter). **Parar** encerra a
resposta, **Limpar** esvazia a página. Há perguntas sugeridas à disposição. Ele mostra quanto tempo as primeiras palavras levaram e a velocidade em
tokens por segundo. Nada do que você digita aqui é salvo.

[screenshot: Testar com uma resposta e a linha de tempo]

---

## 7. Configurações de desempenho

**Configurações > Desempenho** evita que a IA deixe seu PC lento. As alterações valem na hora; um modelo que não cabe mais é
recarregado com os novos limites ou descarregado (ele continua no disco). **Restaurar padrão** restaura a seção.

| Configuração | O que faz | Padrão |
|---|---|---|
| Desempenho | Uma predefinição: **Silencioso** (cerca de metade da velocidade, o PC continua responsivo), **Equilibrado** (boa velocidade, seus programas vêm primeiro), **Rápido** (respostas mais rápidas, outros programas podem ficar mais lentos), **Personalizado** | Equilibrado |
| Memória máxima para IA | A IA nunca usa mais memória do que isso | 80% da memória do PC |
| Sempre deixar livre | Memória mantida livre para seus outros programas | Definido pela predefinição |
| Executar em | **Automático** (placa de vídeo quando ajuda), **Placa de vídeo** (mais rápido, se o modelo couber), **Processador** (mais lento, deixa a placa de vídeo livre para jogos) | Automático |
| Memória de vídeo para IA | Um limite para a memória de vídeo que a IA pode usar | Definido pela predefinição |
| Núcleos do processador | Menos núcleos mantêm seu PC responsivo | Definido pela predefinição |
| Prioridade | **Baixa** (seu próprio trabalho primeiro) ou **Normal** | Baixa |
| Uso máximo do processador | Um teto para o uso do processador | Sem limite (100%) |
| Reduzir quando | A IA roda com a prioridade mais baixa e usa no máximo metade do seu processador, e volta ao normal quando termina. Escolha entre: um jogo ou programa em tela cheia está em execução, o PC está na bateria, um app do Portal está ocupado com um trabalho ao vivo, como ditado | Programa em tela cheia, bateria e app ocupado estão ativados |

**Agendamento de lotes em segundo plano** (no tópico Velocidade e memória) controla o trabalho em segundo plano na fila: pause
enquanto o PC está na bateria, pause enquanto um jogo ou um trabalho gráfico pesado roda e, se quiser, execute só durante a
noite, entre horários que você escolher. O chat interativo, o ditado e os apps que você está usando nunca esperam por ele. As
tarefas de imagem e vídeo que estavam em execução quando o Host reiniciou continuam depois.

Em **Liberar memória quando ocioso**, em **Configurações > Geral**, você escolhe **Manter o modelo carregado**, **Após 5 minutos**
ou **Após 10 minutos** (o padrão é 10 minutos, 5 na bateria). O modelo carrega de novo na próxima vez que um app pedir. Mantê-lo
carregado responde mais rápido, mas usa memória o tempo todo.

Os avisos do controle deslizante dizem se a memória escolhida comporta um modelo inteiro na placa de vídeo, em parte no
processador ou só no processador, e oferecem um modelo menor quando o atual não cabe mais.

[screenshot: Configurações > Desempenho]

**Solução de problemas:** respostas lentas em um PC com placa de vídeo normalmente indicam que o modelo só cabe parcialmente na placa de vídeo. Escolha um modelo menor ou aumente Memória de vídeo para IA. Se o PC travar durante o uso, escolha Silencioso ou reduza o Uso máximo do processador.

---

## 8. Notificações

**Configurações > Notificações** controla as mensagens curtas do Windows exibidas quando algo precisa de você e a janela está fechada. Elas
ficam em silêncio quando um programa em tela cheia está na frente e nunca se repetem mais de uma vez a cada poucos minutos.

| Opção | Significado |
|---|---|
| Um download de modelo termina ou falha | Ativada por padrão |
| Um aplicativo pede aprovação | Ativada por padrão |
| O mecanismo de IA para ou uma verificação falha | Ativada por padrão |
| Um dispositivo pareia ou se conecta de fora | Ativada por padrão (os alertas da [seção 10](#10-dispositivos-neste-pc)) |

Cada uma pode ser desativada separadamente. O **Restaurar padrão** da mesma página as restaura todas.

---

## 9. Permitindo que outros dispositivos usem este PC

**Configurações > Outros dispositivos.** Vem desativado por padrão. Quando ativado, seu próprio notebook ou outro PC da rede
doméstica pode pedir para usar a IA deste PC. Um dispositivo precisa ser pareado com um código primeiro, e cada app nele
ainda precisa da sua aprovação.

### Parear um dispositivo

1. Ative **Permitir que outros dispositivos usem a IA deste PC**. O Windows pode pedir para permitir uma regra de rede.
2. Toque em **Parear um dispositivo**. Um código e um código QR aparecem, e **Copiar link** copia um link de pareamento.
3. No outro dispositivo, abra o app do Portal (ou o Portal AI Host em modo cliente, [seção 12](#12-usar-seu-pc-doméstico-em-um-notebook-modo-cliente)), escolha conectar a um PC e depois escaneie o código, digite-o ou cole o link.
4. Ele confere se está falando mesmo com este PC antes de enviar qualquer coisa e então mostra o nome do PC e uma impressão digital para você confirmar.

O código vale uma única vez, por 5 minutos, para um dispositivo. Tentativas erradas o consomem; crie um novo com
**Parear um dispositivo**. **Cancelar pareamento** encerra isso.

[screenshot: o código de pareamento e o código QR]

### Dispositivos pareados

Cada dispositivo pareado aparece na lista com o horário do último uso e um botão **Remover**. Remover um dispositivo corta
o acesso dele na hora, e as requisições em andamento são encerradas. Para voltar, ele precisa parear de novo. No máximo
**16** dispositivos podem ser pareados.

### Outras configurações deste cartão

- **Também acessar este PC fora de casa** (o relay), veja [a seção 13](#13-fora-de-casa-o-relay-e-a-chave-de-acesso-do-relay). Padrão: ativado quando outros dispositivos estão ativados.
- **Chave de acesso do relay**, veja a seção 13. Padrão: desativado.
- **Dispositivos podem substituir modelos**, veja [a seção 11](#11-controle-de-modelo-e-dois-modelos-ao-mesmo-tempo). Padrão: desativado.

**O que passa pela rede:** as requisições e as respostas trafegam criptografadas entre os seus próprios dispositivos. A
conexão na rede doméstica usa um certificado que o dispositivo fixou no momento do pareamento. Nada vai para um servidor
nosso, exceto, opcionalmente, o relay cego (seção 13).

**Problemas comuns:** *um dispositivo não encontra este PC:* verifique se os dois estão na mesma rede, se este PC está
acordado e se o host está em execução. *o código aparece como "incorreto" ou "esgotado":* crie um novo. *"não está na sua
rede doméstica":* pareie uma vez em casa primeiro.

---

## 10. Dispositivos neste PC

A página **Dispositivos deste PC** mostra um cartão para cada notebook pareado. É o lugar para ver o que cada notebook está
fazendo e para limitá-lo.

[screenshot: Dispositivos neste PC com dois cartões de dispositivo]

### O que um cartão mostra

- Status (Online, Ocioso, Offline), rota (Rede doméstica ou Relay (fora de casa)) e a última vez em que ele apareceu.
- O que ele está executando agora e o que está aguardando.
- As solicitações e os tokens de hoje, com uma barra de 7 dias, por aplicativo.
- O modelo em uso, quem o carregou, a velocidade em tokens por segundo e o tempo até o primeiro byte.

### Controles

| Controle | O que faz |
|---|---|
| Pausar / Retomar | Pausa o dispositivo inteiro ou um de seus aplicativos. O notebook recebe uma resposta clara de "pausado" e usa o próprio plano alternativo, se você tiver definido um. |
| Renomear | Altera o nome exibido para o dispositivo |
| Limites | Prioridade, limites diários, horários silenciosos e modelos permitidos (abaixo) |
| Controle de modelo (interruptor) | Permite que este dispositivo carregue e descarregue modelos. Veja a [seção 11](#11-controle-de-modelo-e-dois-modelos-ao-mesmo-tempo) |
| Recuperar | Descarrega o modelo que este dispositivo carregou. A própria escolha deste PC volta a valer. Nenhum arquivo de modelo é alterado. |
| Esquecer | Remove o dispositivo. O acesso dele é interrompido na hora e o histórico de uso é apagado. Os modelos não são alterados. |

**Limites** (no botão **Limites** do cartão e depois em **Salvar**):

- **Mesma prioridade dos aplicativos deste PC.** Desativado (padrão): os aplicativos deste PC vêm primeiro. Ativado: o
  dispositivo espera na mesma fila.
- **Solicitações por dia** e **Tokens por dia.** Padrão: sem limite. Quando o limite acaba, o dispositivo é avisado para
  voltar depois da meia-noite neste PC.
- **Horários silenciosos**, com **De** e **Até** (no horário deste PC). O dispositivo não recebe respostas nesses horários.
  Padrão: desativado.
- **Modelos que este dispositivo pode usar.** Padrão: todos os modelos.

### Modo jogo

No topo da página. **Padrão: desativado.** Quando ativado, as chamadas de outros dispositivos recebem o aviso de que este PC
está ocupado enquanto você joga, para que os jogos fiquem com a placa de vídeo. Este PC conta como "jogo" quando o Windows
informa um jogo em tela cheia ou quando outro programa mantém a engine 3D da placa de vídeo ocupada em 40% ou mais por cerca
de 10 segundos, então jogos em janela ou em janela sem borda também contam. Ele para de contar cerca de 30 segundos depois
que a carga termina. Se os contadores de gráficos não estiverem disponíveis no seu PC, só a verificação de tela cheia é
usada. O notebook então recorre ao plano alternativo conforme definido nas próprias configurações dele.

### Alertas

Uma notificação do Windows aparece quando um novo dispositivo pareia e quando um dispositivo se conecta pelo relay de fora
de casa. Desative-as em **Configurações > Notificações > Um dispositivo pareia ou se conecta de fora**.

### Dados

Os números de uso são apenas contagens (solicitações e tokens por app por dia, mantidos por 7 dias). Nenhum texto de prompt ou de resposta é armazenado.
**Esquecer** exclui o arquivo de uso desse dispositivo e nada mais.

---

## 11. Controle de modelo e dois modelos ao mesmo tempo

Por padrão, um notebook emparelhado usa o modelo que este PC tem carregado. Você pode dar mais a um dispositivo.

### Controle de modelo

**Configurações > Outros dispositivos**, na linha do dispositivo: **Controle de modelo** (padrão: Desativado). Com ele ativado, o notebook pode:
- carregar e descarregar modelos instalados neste PC,
- escolher onde um modelo é executado (Automático, Placa de vídeo, Memória do sistema ou Somente processador),
- escolher qual dos modelos deste PC cada um de seus próprios apps usa.

Ele nunca pode baixar, remover, verificar ou importar modelos, alterar configurações nem mexer nos seus arquivos, com ou sem a permissão.
Se você desativar, a próxima chamada do dispositivo é recusada. Remover o dispositivo remove a permissão, e emparelhar de novo não a restaura.

O PC mostra quem carregou o quê: "Carregado por <device>: <model> (placa de vídeo)". **Recuperar** (no cartão e em Configurações) descarrega o modelo que um dispositivo carregou. A própria escolha deste PC volta e é carregada na próxima solicitação.

### Dois modelos ao mesmo tempo

Com o Controle de modelo, um notebook pode manter um segundo modelo carregado neste PC, por exemplo, um na placa de vídeo e outro na memória do sistema.
- Seu modelo fica no primeiro slot. O modelo de um dispositivo vai para o segundo slot, então o dispositivo nunca tira o seu modelo só para colocar o dele.
- Cada slot tem sua própria fila, então dois modelos podem responder ao mesmo tempo. Uma solicitação que indica o segundo modelo vai para ele; qualquer outra vai para o seu.
- Antes de carregar, o host soma o que o outro slot já usa e compara com os seus limites. Um segundo modelo que não cabe é recusado ("memória insuficiente"). Nada é interrompido em silêncio.
- As suas escolhas sempre prevalecem. Se você escolher outro modelo, descarregar um ou se o seu modelo precisar da memória, o modelo do dispositivo é interrompido e o dispositivo é avisado.
- O segundo modelo de um dispositivo nunca fica carregado para sempre; ele é descarregado como qualquer outro quando fica ocioso.
- **Somente processador** executa um modelo sem camadas gráficas, usando cerca de metade do processador; por exemplo, um modelo auxiliar no processador enquanto outro usa a placa de vídeo.

[screenshot: Página Modelos com dois modelos carregados por proprietários diferentes]

### Dispositivos podem substituir modelos

**Configurações > Outros dispositivos > Dispositivos podem substituir modelos** (padrão: Desativado). Desativado: um dispositivo não consegue descarregar um modelo que os seus próprios apps estão usando. Ativado: ele consegue, e seus apps carregam o modelo de novo na próxima solicitação. Com dois dispositivos, o primeiro a carregar mantém o seu modelo.

---

## 12. Usar seu PC doméstico em um notebook (modo cliente)

O modo cliente faz com que o Portal AI Host em um notebook use a IA de outro PC seu em vez de executar um modelo por conta própria. Os aplicativos no
notebook funcionam como antes.

### Configuração

1. No PC doméstico, ative **Permitir que outros dispositivos usem a IA deste PC** e clique em **Parear um dispositivo** ([seção 9](#9-permitindo-que-outros-dispositivos-usem-este-pc)). Clique em **Copiar link** e envie o link para o notebook.
2. No notebook, abra **Configurações > PC doméstico** (ou escolha **Usar meu PC doméstico** na janela de boas-vindas).
3. Em **Onde a IA é executada**, escolha **Usar meu PC doméstico**. Uma janela **Usar meu PC doméstico** é aberta. Cole o link com **Colar link**, clique em **Próximo**, confira o nome e a impressão digital do PC e clique em **Parear**. Dê um nome ao notebook.
4. Início agora mostra o nome do PC e um status: **Conectado - rede doméstica**, **Conectado - via relay**, **Conectando...** ou **Inacessível**.

[screenshot: a janela de pareamento no notebook]

### Configurações (Configurações > PC doméstico)

| Configuração | Opções | Padrão |
|---|---|---|
| Onde a IA é executada | Este PC / Usar meu PC doméstico | Este PC |
| Se o PC doméstico estiver inacessível | **Nenhum** (os aplicativos usam a IA integrada deles) / **Usar o modelo deste notebook** (carrega sob demanda) | Nenhum |
| Conexão fora de casa | **Automático** / **Manual** (nesse caso, a opção **Usar relay** vale só para esta sessão e é redefinida quando o aplicativo é fechado) | Automático |

- Na primeira vez que o PC doméstico não puder ser alcançado, você é perguntado uma única vez o que fazer; pode mudar isso aqui a qualquer momento.
- **Parear PC** pareia novamente; **Desparear** esquece o PC (os modelos e os downloads continuam como estão); **Trocar PC** (em Início) abre essas configurações; **Executar IA aqui** (em Início) sai do modo cliente e mantém o pareamento salvo.
- Com o Controle de modelo concedido pelo PC doméstico, **Modelos em <nome do PC>** aparece com os botões Carregar, Descarregar e de posicionamento, além de **Modelo do PC para cada aplicativo**. Sem isso, a página mostra "Peça ao proprietário de <nome do PC> para ativar o Controle de modelo para este notebook".
- Um notebook em modo cliente não aceita conexões de outros dispositivos e não pode servir de intermediário para o seu PC doméstico.

### O que acontece com os modelos do próprio notebook

Ao entrar no modo cliente, o modelo carregado no notebook é descarregado para liberar memória. Os arquivos de modelo, os downloads e a pasta de modelos
ficam intactos. Ao sair, o modelo é carregado novamente quando solicitado.

### Solução de problemas

- **Inacessível:** verifique se o PC de casa está ligado e na mesma rede, ou ative o relay.
- **"Este notebook foi removido do PC":** o PC de casa o removeu. Escolha **Parear novamente**.
- **"A identidade de <PC> mudou":** o certificado do PC não corresponde mais ao que o notebook salvou. Se você não esperava
  isso, não pareie novamente. Caso contrário, despareie e depois pareie novamente.
- **Falha ao parear de fora de casa:** pareie uma vez em casa primeiro; o link de pareamento precisa apontar para um endereço da sua rede doméstica.
- **Pausado, horas silenciosas, um jogo em execução ou um limite diário já esgotado:** o PC explica ao notebook o motivo; o notebook usa seu método alternativo.

**Onde isso fica armazenado:** o notebook guarda o pareamento na pasta de dados do host, em `client\`. A chave do dispositivo e os
tokens são protegidos para o seu usuário do Windows. **Desparear** remove esses itens. Os backups da pasta não podem ser restaurados em outro usuário do Windows.

---

## 13. Fora de casa: o relay e a chave de acesso do relay

O relay permite que um dispositivo emparelhado acesse seu PC de qualquer lugar. **Configurações > Outros dispositivos > Também acessar este PC fora de
casa.**

- Seu PC se conecta a um pequeno serviço de relay. O relay só repassa bytes criptografados que ele não consegue ler e não guarda nenhum
  conteúdo. Cada dispositivo ainda precisa ser emparelhado e assina cada solicitação.
- A linha de status mostra **Acessível fora de casa**, **Somente rede doméstica**, **Conectando ao relay...** ou **Não é possível acessar
  o relay**.
- Funciona pela porta web comum, então a maioria das redes de escritório permite.
- **Dispositivos de empresa:** o conteúdo de trabalho vai para o seu PC pessoal. Confira primeiro as regras da sua empresa.

### Chave de acesso do relay

**Configurações > Outros dispositivos > Chave de acesso do relay** (padrão: desativado). Quando está ativada, só os dispositivos emparelhados com a chave no código de emparelhamento conseguem acessar este PC pelo relay, o que impede que estranhos ocupem os slots do relay do seu PC.

- Ative **antes de emparelhar**. Os dispositivos emparelhados antes precisam ser emparelhados de novo para usar o relay (a rede doméstica continua funcionando).
- **Nova chave** cria uma chave nova depois de uma confirmação. Todo dispositivo emparelhado precisa ser emparelhado de novo para usar o relay; em casa nada
  muda. Remover um dispositivo não altera a chave, então use **Nova chave** depois de remover um dispositivo em que você não confia.
- Se o arquivo de chave não puder ser usado, o relay fica desligado em vez de aberto, e a rede doméstica continua funcionando. Um arquivo de chave danificado
  é guardado à parte com um nome `.bad` e nunca é sobrescrito.
- Se a opção não quiser ficar ligada, talvez o serviço de relay precise ser atualizado do lado dele. Desligue a opção de novo.

**Limites:** o relay limita a velocidade e a quantidade de dados que um dispositivo pode enviar, para que um único dispositivo não sobrecarregue o serviço. O uso normal fica bem abaixo desses limites.

---

## 14. Privacidade e relatórios de falha

- **Sem análise de dados nem rastreamento de uso.** Só um relatório de falha pode sair do seu PC, e apenas se você deixar ativado.
- **Seu texto fica nas suas máquinas.** Os prompts e as respostas nunca são salvos nem registrados no host. Os logs guardam apenas
  contagens, tempos e estados.
- **Os relatórios de falha vêm ativados por padrão, e você pode desativá-los.** Se a janela ou o host em segundo plano travar, um
  relatório curto ajuda a gente a corrigir. Desative isso quando quiser em **Configurações > Privacidade > Enviar relatórios de falha**;
  a parada é imediata. A janela de boas-vindas tem a mesma opção, marcada por padrão, antes de qualquer coisa ser enviada.
  - **Enviado:** o tipo de erro e onde ele aconteceu (nomes de função e de módulo), as versões do app e do Windows, se é uma versão
    da Store e se veio da janela ou do host.
  - **Nunca é enviado:** prompts ou respostas, tudo que você digita, nomes de arquivos ou caminhos de pastas, o nome do computador
    ou do usuário, quais apps usam o host ou seu endereço IP. O texto do erro é descartado.
  - **Fica guardado por 90 dias** e depois é excluído.
  - **O que é enviado** (Configurações > Privacidade) abre a página de privacidade.
- **Tudo é criptografado** quando sai deste PC para outro dos seus dispositivos.
- **Política de privacidade:** Sobre > **Política de privacidade**.
- Dúvidas ou pedido para excluir um relatório: mindthaapp@gmail.com.

[screenshot: Configurações > Privacidade com o botão de relatórios de falha]

---

## 15. Onde seus dados ficam salvos, backup e remoção

Tudo fica na pasta de dados do próprio app. **Sobre > Abrir pasta de dados** abre essa pasta.

| O que | Onde (dentro da pasta de dados) | Fazer backup? |
|---|---|---|
| Modelos baixados | `models\`, ou `Portal AI Host Models\` dentro da pasta que você escolheu em Configurações | Opcional. Eles podem ser baixados de novo. São grandes. |
| Configurações | `settings.json` | Sim |
| Apps permitidos e seus tokens | O armazenamento de apps do host | Não portátil (protegido para o seu usuário do Windows) |
| Dispositivos pareados, limites e estatísticas de uso | O armazenamento de dispositivos do host e um pequeno arquivo de estatísticas por dispositivo | Não portátil |
| Pareamento do notebook (modo cliente) | `client\` | Não portátil. Parear novamente em um novo PC. |
| Logs | `logs\` (rotativo, limitado a 10 MB) | Não |
| Arquivo de descoberta para apps | `discovery\host.json` | Não |

**Fazer backup:** feche o Portal AI Host e depois copie a pasta de dados. Configurações e modelos podem ser restaurados copiando-os de volta. As permissões
dos apps, os pareamentos de dispositivos e os tokens são protegidos para o seu usuário do Windows e o seu PC, então, em um novo PC, você permite os apps e
pareia os dispositivos novamente.

**Remover:**
- *Um modelo:* **Modelos > Remover**. Só os arquivos que o host baixou são excluídos.
- *Sobras:* **Modelos > Liberar espaço**.
- *Um dispositivo:* **Esquecer** (Dispositivos neste PC) ou **Remover** (Configurações).
- *O acesso de um app:* **Remover acesso** (Dispositivos e aplicativos).
- *Tudo:* desinstale o app. Uma pasta de modelos personalizada que você escolheu continua no lugar; exclua você mesmo a pasta `Portal AI Host Models`
  que fica dentro dela, se quiser que ela suma.

O app nunca exclui nada que não tenha criado, nunca sobrescreve seus arquivos e um modelo que você adicionou só é removido na cópia que o host mantém (seu
arquivo original fica intacto).

---

## HomeLab: meus serviços de casa estão no ar?

A aba HomeLab é um painel de status somente leitura para os servidores e dispositivos que você mantém em casa, como um servidor de mídia ou um NAS. Ela só verifica se cada um responde. Nunca inicia, para nem altera nada neles.

- **Adicionar serviço** pede um nome, um grupo opcional, o tipo de verificação e o endereço. Uma verificação de página web precisa de um endereço http:// ou https://. Uma verificação de porta precisa de uma porta. Uma verificação de ping recorre à porta se o ping estiver bloqueado.
- Cada cartão mostra um ponto e uma palavra (No ar, Lento, Não responde, Pausado, Ainda não verificado). Passe o mouse sobre um cartão para ver o tempo de resposta e quando ele esteve no ar por último. Pressione Enter em um cartão para editá-lo, Delete para removê-lo (você é avisado antes), Alt+Up e Alt+Down para movê-lo.
- Os serviços são verificados mais ou menos uma vez por minuto, alguns por vez, com um tempo limite de 5 segundos. Um serviço fica "Não responde" depois de duas verificações sem sucesso seguidas. Você recebe uma notificação por cada indisponibilidade, e as verificações ficam pausadas enquanto um jogo ou um app em tela cheia estiver em execução.
- Por padrão, só endereços da sua rede doméstica são aceitos. Para um endereço público, marque "Este endereço fica fora da minha casa".
- A lista é guardada em homelab.json na pasta de dados do host. Ela nunca guarda senhas nem tokens; um arquivo que os contenha não é lido, e a aba avisa isso.

## 16. Atalhos de teclado

| Teclas | Ação |
|---|---|
| Ctrl+1 | Início |
| Ctrl+2 | Modelos |
| Ctrl+3 | Dispositivos e aplicativos |
| Ctrl+4 | Dispositivos deste PC |
| Ctrl+5 | Testar |
| Ctrl+, | Configurações |
| F1 | Sobre |
| Ctrl+Enter | Perguntar, em Testar |
| Esc | Fechar Novidades ou uma caixa de diálogo |

A lista também fica no menu do app > **Atalhos de teclado**.

Aparência: **Configurações > Aparência** oferece Tema (padrão: a configuração do seu Windows), Material da janela (Mica), Cantos
(Arredondado), Densidade (Padrão), Tamanho do texto (Normal) e Movimento (Seguir o Windows). O alto contraste do Windows sempre usa
cores sólidas do sistema.

---

## 17. Solução de problemas e perguntas frequentes

**O host diz que não está em execução.** Pressione **Iniciar Portal AI Host** no Início. Se ele não conseguir iniciar, reinicie o PC; se isso
não resolver, reinstale pela Microsoft Store.

**"Outro usuário do Windows neste PC já está executando o Portal AI Host."** Peça para essa pessoa fechar o app, ou entre no PC como esse usuário.

**As respostas estão lentas.** Veja a seção 7. Um modelo grande demais para a sua memória de vídeo roda em parte no processador.

**Um app diz que não há IA disponível.** Verifique se o app está permitido (Dispositivos e aplicativos), se não está pausado e se há um modelo
instalado que não seja grande demais para o PC.

**A primeira resposta é lenta e as seguintes são rápidas.** O modelo estava descansando. Ele carrega na primeira solicitação. Escolha **Manter o
modelo carregado** em Configurações > Geral para evitar isso.

**Meus dados são enviados para algum lugar?** Não. Os prompts e as respostas ficam nos seus dispositivos. Só os relatórios de falha podem sair (seção 14), e
você pode desativá-los.

**Posso usar sem internet?** Sim, depois que um modelo for baixado.

**Isso custa alguma coisa?** Não.

**Qual modelo devo escolher?** O recomendado. Escolha um menor se o PC estiver lento, ou um maior se você quiser respostas melhores e tiver memória de sobra.

**O download travou em "Verificando o download"?** Espere. Arquivos grandes levam um minuto para ser verificados.

**O pareamento diz "muitos dispositivos".** O limite é de 16 dispositivos. Remova um.

**Onde fica o ícone na bandeja?** Clique na seta perto do relógio para mostrar os ícones ocultos.

Se você continuar com problemas, use **Sobre > Copiar versão**, escreva para mindthaapp@gmail.com e cole a versão na sua
mensagem.

---

## 18. Vem por aí

Esses recursos estão planejados, mas ainda não estão no app.

- **Categorias de Modelo na página Modelos:** agrupadas por tarefa (conversa e escrita, programação, raciocínio, visão, embeddings, fala)
  com filtros e busca.
- **Escolher qual Modelo responde**, e modelos que pedem ajuda uns aos outros, no AI Portal.
- **Versão para macOS.**

---

## 19. Suporte

- **Comentários e ideias:** Sobre > **Enviar comentários ou sugerir uma ideia**.
- **Dúvidas sobre suporte e privacidade:** mindthaapp@gmail.com.
- **Versão:** o item Sobre mostra ela, e **Copiar versão** a coloca na área de transferência para você incluir na sua mensagem.
- **Licenças:** o Portal AI Host inclui o llama.cpp (licença MIT), que executa os modelos no seu PC. Os modelos são baixados
  sob suas próprias licenças (Apache 2.0 ou MIT). Veja Sobre.
