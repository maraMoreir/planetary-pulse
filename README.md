# Planetary Pulse

Plataforma de monitoramento de eventos naturais da Terra. Um worker sincroniza periodicamente os eventos
da [EONET (NASA)](https://eonet.gsfc.nasa.gov/docs/v3), normaliza categorias e geometrias, cruza cada evento
novo ou alterado com as **áreas monitoradas** cadastradas e expõe consultas rápidas e filtradas por uma
Minimal API.

**Stack:** .NET 11 · C# 15 · ASP.NET Core Minimal APIs · EF Core 11 (PostgreSQL ou SQLite) · HybridCache ·
PostGIS · Microsoft.Extensions.Http.Resilience (Polly) · OpenTelemetry + Prometheus · xUnit · GitHub Actions ·
Docker/Render · frontend em HTML/CSS/JS puro
com globo 3D ([globe.gl](https://github.com/vasturiano/globe.gl)).

## O que o Planetary Pulse faz

O Planetary Pulse responde a uma pergunta simples: **"tem algum evento natural ativo ameaçando os lugares que me importam?"**

A NASA mantém a [EONET](https://eonet.gsfc.nasa.gov/), um catálogo público de eventos naturais em andamento no
planeta: incêndios florestais, vulcões em atividade, tempestades e furacões, icebergs, inundações e outros. São
milhares de ocorrências, cada uma com a sua localização (um ponto, uma trajetória ou uma área) e, muitas vezes,
uma medida de intensidade (velocidade do vento em nós, área queimada em acres etc.).

O Planetary Pulse transforma esse catálogo bruto em monitoramento:

1. **Acompanha a EONET automaticamente.** A cada 15 minutos busca os eventos abertos e os encerrados recentemente,
   corrige e padroniza os dados (categorias, coordenadas) e guarda um histórico do que mudou em cada evento:
   o furacão que avançou, o incêndio que cresceu, o evento que foi encerrado.
2. **Deixa você cadastrar áreas monitoradas.** Uma área é um lugar com um raio de interesse: uma reserva
   ambiental, uma cidade, uma rota, uma fábrica, uma plataforma de petróleo.
3. **Cruza eventos com áreas.** Sempre que um evento surge ou muda, o sistema calcula a distância até cada área e
   registra um **impacto** com severidade (`low`, `moderate`, `high`, `critical`), considerando a proximidade e a
   intensidade do evento. Quando o evento termina ou se afasta, o impacto é resolvido sozinho.
4. **Avisa quem precisa saber.** Impactos novos a partir de uma severidade mínima disparam um webhook
   (formato compatível com Slack, Discord, Teams via conector ou qualquer endpoint seu).
5. **Dá contexto.** Para cada evento, o painel mostra o clima da última semana no local (temperatura, chuva, vento e
   umidade da NASA POWER) e pode trocar o fundo do globo pela imagem de satélite do dia anterior (NASA GIBS).
6. **Responde rápido.** Uma API permite buscar eventos por categoria, status, período e proximidade de um ponto, ver
   os detalhes e o histórico de um evento, e perguntar "o que está afetando esta área agora?".

Exemplos de uso:

- Uma ONG cadastra reservas indígenas e unidades de conservação e vê na hora quais estão com incêndios ativos por perto.
- Uma empresa de logística cadastra rotas e centros de distribuição e é avisada quando uma tempestade se aproxima.
- Uma prefeitura ou seguradora consulta quais eventos estão a menos de 200 km de um município.

Este repositório é o MVP completo: API, worker de sincronização e cruzamento, alertas por webhook, painel web,
CI e deploy em container (veja *Deploy*).

## Como rodar

```bash
# Desenvolvimento (SQLite local, sem dependências)
dotnet run --project src/PlanetaryPulse.Api
# → http://localhost:5157            painel com o globo 3D
# → http://localhost:5157/scalar/v1  documentação interativa da API

# PostgreSQL + API em containers
docker compose up --build
# → http://localhost:8080

# Testes (SQLite)
dotnet test
# Mesma suíte contra PostgreSQL + PostGIS (cada execução usa um banco descartável)
PULSE_TEST_POSTGRES="Host=localhost;Username=postgres;Password=postgres" dotnet test
```

O banco é criado e atualizado sozinho na partida (EF Core migrations), nos dois provedores.

## Configuração

Tudo pode vir do `appsettings.json` ou de variáveis de ambiente (`:` vira `__`, ex.: `Database__Provider`).

| Chave | Padrão | Para quê |
|---|---|---|
| `Database:Provider` | `Sqlite` | `Sqlite` ou `Postgres` |
| `ConnectionStrings:Pulse` | `Data Source=planetary-pulse.db` | Connection string do provedor escolhido |
| `DATABASE_URL` | (vazio) | Alternativa no formato `postgresql://user:senha@host/db?sslmode=require` (Neon, Render, Heroku); tem prioridade sobre a connection string |
| `Sync:Enabled` / `Sync:Interval` | `true` / `00:15:00` | Liga o worker e define o intervalo |
| `Sync:ClosedLookbackDays` | `30` | Quantos dias de eventos encerrados buscar |
| `Eonet:BaseUrl`, `Eonet:AttemptTimeout`, `Eonet:TotalTimeout` | API v3, 30 s, 3 min | Cliente da EONET |
| `Power:BaseUrl` | `https://power.larc.nasa.gov/api/` | Cliente da NASA POWER |
| `Alerts:WebhookUrls` | `[]` | Lista de URLs que recebem os alertas (`Alerts__WebhookUrls__0`, `__1`…) |
| `Alerts:MinimumSeverity` | `Moderate` | Severidade mínima para alertar |
| `Alerts:MaxAlertsPerCycle` | `20` | Acima disso, manda um resumo em vez de um alerta por impacto |

## Estrutura

```
src/
  PlanetaryPulse.Domain/          Entidades, Value Objects e regras (sem dependências externas)
    Geo/                          GeoCoordinate, GeoRadius, GeoBoundingBox, GeoShape (Point/Line/Polygon)
    Events/                       NaturalEvent (agregado), EventCategory, histórico, snapshot da fonte
    Areas/                        MonitoredArea
    Impacts/                      AreaImpactMatch, ImpactAssessor (regra de cruzamento e severidade)
  PlanetaryPulse.Infrastructure/
    Eonet/                        Cliente HTTP tipado + normalizador do payload
    Persistence/                  DbContext (Postgres) + SqlitePulseDbContext, conversores, índices e Migrations/{Postgres,Sqlite}
    Sync/                         EventSyncService (um ciclo), EonetSyncWorker (BackgroundService), WriteGate (locks)
    Impacts/                      ImpactMatcher (persiste as correspondências) e AlertDispatcher (webhooks)
    Climate/                      Cliente da NASA POWER e ClimateService (resumo da semana, cacheado)
    Queries/                      Lado de leitura com cache, AreaService, DTOs
    Observability/                Métricas
  PlanetaryPulse.Api/             Minimal APIs, validação, ProblemDetails, OpenAPI, /metrics, /health
    wwwroot/                      Painel web: index.html, css/, js/ (app, api, tesseract) e vendor/ (globe.gl, texturas, fontes)
tests/PlanetaryPulse.Tests/       Domínio, normalizador, migrations e testes de API ponta a ponta (EONET/POWER/webhook falsos)
.github/workflows/ci.yml          CI: build + testes em SQLite e PostgreSQL/PostGIS + build da imagem Docker
Dockerfile, render.yaml           Imagem de produção e blueprint de deploy no Render
```

## Endpoints

| Método | Rota | Descrição |
|---|---|---|
| GET | `/api/v1/events` | Busca paginada. Filtros: `category`, `status` (`open`/`closed`/`all`), `from`, `to`, `lat`+`lon`+`radiusKm`, `page`, `pageSize` (≤ 100) |
| GET | `/api/v1/events/map` | Todos os eventos filtrados em formato compacto, sem paginação (usado pelo globo; até 20.000 pontos) |
| GET | `/api/v1/events/{id}` | Detalhes, fontes, geometrias (GeoJSON, `[lon, lat]`) e histórico de atualizações |
| GET | `/api/v1/events/{id}/climate` | Clima dos últimos 7 dias disponíveis no local do evento (NASA POWER); `503` se a POWER estiver fora |
| POST | `/api/v1/monitored-areas` | Cadastra área (`name`, `kind`, `latitude`, `longitude`, `radiusKm`) e já cruza com os eventos abertos |
| PUT | `/api/v1/monitored-areas/{id}` | Edita nome, tipo, centro e raio; se a região mudou, refaz o cruzamento |
| GET | `/api/v1/monitored-areas` | Lista áreas com a contagem de impactos ativos |
| DELETE | `/api/v1/monitored-areas/{id}` | Remove a área e as correspondências dela |
| GET | `/api/v1/monitored-areas/{id}/impacts` | Eventos ativos próximos/sobrepostos, por severidade e distância |
| GET | `/api/v1/categories` | Catálogo de categorias com contagem de eventos (cacheado) |
| GET | `/api/v1/sync/status` | Resultado do último ciclo de sincronização |
| GET | `/` | Painel web (globo 3D, filtros, áreas, impactos e navegação temporal) |
| GET | `/scalar/v1` | Documentação interativa da API (Scalar), onde dá para testar os endpoints |
| GET | `/health`, `/metrics`, `/openapi/v1.json` | Saúde (inclui banco), métricas Prometheus, contrato OpenAPI |

Exemplos:

```bash
curl "localhost:5157/api/v1/events?category=wildfires&status=open&from=2026-11-01T00:00:00Z"
curl "localhost:5157/api/v1/events?lat=-30.03&lon=-51.23&radiusKm=200"
curl -X POST localhost:5157/api/v1/monitored-areas -H 'content-type: application/json' \
     -d '{"name":"Porto Alegre","kind":"city","latitude":-30.03,"longitude":-51.23,"radiusKm":50}'
```

Erros de entrada voltam como `400 ValidationProblem` (RFC 9457) com a lista de erros por campo.

## Painel web

Ao abrir `http://localhost:5157` aparece o painel de monitoramento, com visual de console de missão espacial
(tema escuro, tipografia técnica, detalhes em âmbar e azul-gelo). Ele consome só a API acima e funciona offline:
bibliotecas, texturas e fontes estão em `wwwroot/vendor`.

- **Globo 3D:** a Terra à noite com milhares de eventos plotados, coloridos por categoria. A altura do ponto
  acompanha a magnitude. Arraste para girar, role para aproximar e clique num ponto para abrir o evento.
- **Telemetria e filtros** (à esquerda): totais de eventos visíveis, ativos, áreas e impactos; filtros por status,
  período e categoria. O primeiro clique numa categoria isola essa categoria, e os seguintes ligam ou desligam outras.
- **Evento** (à direita): categoria, status, posição, magnitude, datas, fontes e o histórico de mudanças. Tempestades
  mostram a trajetória no globo.
- **Áreas monitoradas:** lista com os impactos ativos. Em "+ Nova área", clique no globo para escolher o centro,
  ajuste o raio (com prévia no globo) e cadastre. O cruzamento com os eventos abertos acontece na hora.
  As áreas aparecem como círculos, em laranja e pulsando quando há impacto. Dentro de uma área, "Editar área"
  reabre o formulário (dá para mover o centro clicando no globo) e "Remover área" a exclui (pede confirmação).
- **Clima no local:** ao abrir um evento, o painel mostra temperatura média e máxima, chuva acumulada, vento e
  umidade dos últimos 7 dias disponíveis (NASA POWER), com um mini gráfico de máxima diária e chuva.
- **Camada de satélite:** o seletor "Noite / Satélite" troca a textura do globo pelo mosaico VIIRS (NOAA-20)
  True Color do dia anterior, em tiles da NASA GIBS que carregam conforme o zoom.
- **Celular e tablet:** em telas de até 900 px de largura (ou celular deitado), o globo ocupa a tela toda e os
  painéis viram gavetas que sobem de uma barra inferior com três abas: Filtros, Tempo e Detalhes. Tocar num evento
  abre os detalhes sozinho; tocar no globo vazio fecha a gaveta. Em "+ Nova área", a gaveta encolhe para deixar
  o globo livre para o toque que marca o centro.
- **Tesseract: navegação temporal.** Um hipercubo 4D girando em tempo real (projeção 4D → 3D → 2D desenhada em
  canvas) é o controle da linha do tempo. Arraste o controle para escolher um momento, e o globo passa a mostrar
  os eventos ativos naquela data, dentro da janela escolhida (7, 30 ou 90 dias). O ▶ percorre todo o histórico,
  e a rotação do hipercubo acompanha o tempo. "Agora" volta ao modo ao vivo.
- **Tela de carregamento:** enquanto os dados chegam, uma tela com um planeta em órbita cobre o painel. Se demorar
  mais de 3 segundos, aparece um aviso de que o servidor é gratuito, hiberna quando fica sem acesso e pode levar
  alguns segundos para abrir.
- **Barra superior:** status da última sincronização com a EONET (atualizado a cada 30 s; o globo recarrega
  sozinho quando um novo ciclo termina), relógio UTC e link para a documentação da API.

## Telas

**Área monitorada com impactos.** Los Angeles cadastrada com raio de 300 km: o círculo fica laranja e pulsa quando há
impacto ativo, e o painel da direita lista os incêndios próximos por severidade e distância.

![Painel com a área de Los Angeles e os incêndios que a afetam](docs/telas/painel-area-impactos.jpg)

**Navegação temporal pelo tesseract.** Viajando no tempo até 03/11/2024: o globo mostra só os eventos ativos naquele
momento, e o painel da direita traz os detalhes e o histórico do evento selecionado.

![Painel em modo de viagem no tempo, com um incêndio no Paraguai selecionado](docs/telas/painel-tesseract-tempo.jpg)

## Sincronização

A cada `Sync:Interval` (padrão 15 min, e uma vez na partida) o worker:

1. Busca `status=open` e `status=closed&days={Sync:ClosedLookbackDays}` (padrão 30) em paralelo.
2. Normaliza: categoria EONET → categoria do domínio (ex.: `seaLakeIce` e `snow` → `ice-snow`), coordenadas
   `[lon, lat]` → `GeoCoordinate` validada, polígono usa o anel externo. Eventos sem geometria válida são descartados e contados.
3. Faz upsert em lotes. `NaturalEvent.Apply` compara com o estado salvo e devolve o que mudou
   (nova geometria, magnitude, encerramento, reabertura, detalhes), registrando cada mudança no histórico.
4. Para cada evento criado ou com mudança espacial/de status, reavalia o cruzamento com as áreas.
5. Grava um `SyncRun` (auditoria), invalida o cache por tag e dispara os alertas dos impactos novos.

Com PostgreSQL, só uma instância sincroniza por vez (`pg_try_advisory_lock`) e as gravações de sync e de áreas
são serializadas entre réplicas por um advisory lock (`WriteGate`). Com SQLite o lock é local ao processo.

## Alertas por webhook

Configure `Alerts:WebhookUrls`. A cada ciclo, cada impacto novo com severidade ≥ `Alerts:MinimumSeverity` vira
um `POST` JSON com `type` (`area.impact`), área, evento, severidade, distância, link e os campos `text` (Slack) e
`content` (Discord), então funciona direto nesses serviços. Falhas de entrega são registradas em log e na métrica
`impact_alerts_sent_total{outcome}`, sem interromper o sync.

Uma falha da EONET não derruba a API: o ciclo fica registrado como `Failed` com a mensagem de erro e o próximo ciclo tenta de novo.

## Cruzamento espacial e severidade

Cada área é um `GeoRadius` (centro + raio em km). Para um evento aberto, mede-se a distância da geometria
mais recente até o centro da área (Haversine; 0 se o centro está dentro do polígono do evento):

| Distância / raio | Severidade |
|---|---|
| ≤ 25% | `critical` |
| ≤ 50% | `high` |
| ≤ 100% | `moderate` |
| ≤ 150% (faixa de alerta) | `low` |

Magnitude alta (tempestade ≥ 64 kts, incêndio ≥ 10.000 acres) sobe um nível. Quando o evento encerra ou
se afasta, a correspondência é marcada como resolvida (`isActive=false`, `resolvedAt`), preservando o registro.

Busca por proximidade:

- **PostgreSQL:** coluna gerada `location geography(Point,4326)` com índice GiST e `ST_DWithin` (PostGIS).
- **SQLite:** pré-filtro por *bounding box* nas colunas indexadas `LatestLatitude/LatestLongitude` (com suporte a
  caixas que cruzam o antimeridiano), seguido do Haversine exato em memória.

## Banco de dados

`Database:Provider` = `Sqlite` (padrão) ou `Postgres`, connection string em `ConnectionStrings:Pulse` (ou `DATABASE_URL`).
O schema é versionado com EF Core migrations, com um conjunto por provedor (`Migrations/Postgres` e `Migrations/Sqlite`),
aplicado na partida. O PostgreSQL precisa da extensão PostGIS (a migration roda `CREATE EXTENSION IF NOT EXISTS postgis`).
Bancos SQLite antigos, criados antes das migrations, são recriados automaticamente (os dados voltam no próximo sync).

```bash
# Nova migration (exemplo)
dotnet ef migrations add NomeDaMudanca -p src/PlanetaryPulse.Infrastructure -c PulseDbContext -o Persistence/Migrations/Postgres
dotnet ef migrations add NomeDaMudanca -p src/PlanetaryPulse.Infrastructure -c SqlitePulseDbContext -o Persistence/Migrations/Sqlite
```

Índices: `(Status, Category, LastObservedAt)`, `LastObservedAt`, `(LatestLatitude, LatestLongitude)` nos eventos;
`(EventId, ObservedAt)` único nas geometrias; `(AreaId, EventId)` único e `(AreaId, IsActive, Severity)` nas correspondências.

## Cache, resiliência e métricas

- **Cache:** `HybridCache` para buscas, detalhes, catálogo e impactos, com tags (`events`, `catalog`, `areas`, `impacts`).
  O sync invalida `events`/`catalog`/`impacts` ao concluir; cadastrar área invalida `areas`/`impacts`.
  Registrar um `IDistributedCache` (ex.: Redis) liga o L2 distribuído sem mudar código.
- **Resiliência:** `AddStandardResilienceHandler` nos clientes da EONET, da POWER e dos webhooks (rate limiter, timeout total, retry
  exponencial com jitter, circuit breaker, timeout por tentativa), configurável em `Eonet:*`.
- **Métricas** em `/metrics`: `eonet_events_upserted_total{operation,category}`, `area_impacts_matched_total{severity}`,
  `eonet_sync_runs_total{outcome}`, `eonet_events_rejected_total`, `impact_alerts_sent_total{outcome}`, `eonet_sync_duration_seconds`, além das métricas HTTP do ASP.NET Core.

## C# 15 no código

- **Hierarquia `closed`:** `GeoShape` (`PointShape`, `LineShape`, `PolygonShape`): `switch` exaustivos sem `default`.
- **Union types:** `NormalizationResult(EventSnapshot, RejectedEvent)`, `SearchValidation`, `CreateAreaValidation`.
- **Extension members** (C# 14): `changes.AffectsImpacts` em `EventChanges`.

## Integração contínua

`.github/workflows/ci.yml` roda a cada push e pull request: restore, build (warnings tratados como erro), a suíte
inteira em SQLite e de novo em PostgreSQL 17 + PostGIS (service container), publica os resultados `.trx` e por fim
valida o build da imagem Docker.

## Deploy (Render + Neon)

A aplicação é um único container (`Dockerfile`, imagem `aspnet:11.0`, usuário não-root, porta 8080). O blueprint
`render.yaml` descreve o serviço; o banco é um PostgreSQL gerenciado com PostGIS, como o Neon (plano gratuito).

1. **Banco (Neon):** crie um projeto em neon.tech e copie a connection string **direta** (o host *sem* `-pooler`).
   O pooler do Neon trabalha em modo transação e não segura os advisory locks de sessão usados pelo sync.
2. **Serviço (Render):** em render.com, *New → Blueprint*, escolha este repositório e o Render lê o `render.yaml`.
   Quando pedir, cole a URL do Neon em `DATABASE_URL` (e, se quiser alertas, uma URL em `Alerts__WebhookUrls__0`).
3. O primeiro deploy aplica as migrations, habilita o PostGIS e roda o primeiro sync. `/health` é o health check.
4. Cada push na `main` gera um novo deploy (`autoDeploy`).

Observações do plano gratuito do Render: o serviço dorme após ~15 min sem acessos e acorda no próximo acesso
(a primeira resposta demora). Nesse primeiro momento o próprio HTML ainda não chegou ao navegador, então quem
espera vê a tela de espera do Render ou a aba carregando; assim que a página chega, o painel mostra a tela de
carregamento com o aviso de servidor gratuito até os dados ficarem prontos. Enquanto dorme, o worker não sincroniza; ao acordar, ele roda um ciclo na hora.
Para monitoramento contínuo, use um plano pago ou um ping externo periódico em `/health`.

Também dá para rodar a mesma imagem em qualquer lugar com Docker: `docker compose up --build` sobe API + PostGIS.
