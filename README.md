# Planetary Pulse

Plataforma de monitoramento de eventos naturais da Terra. Um worker sincroniza periodicamente os eventos
da [EONET (NASA)](https://eonet.gsfc.nasa.gov/docs/v3), normaliza categorias e geometrias, cruza cada evento
novo ou alterado com as **áreas monitoradas** cadastradas e expõe consultas rápidas e filtradas por uma
Minimal API.

**Stack:** .NET 11 · C# 15 · ASP.NET Core Minimal APIs · EF Core 11 (PostgreSQL ou SQLite) · HybridCache ·
Microsoft.Extensions.Http.Resilience (Polly) · OpenTelemetry + Prometheus · xUnit · frontend em HTML/CSS/JS puro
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
4. **Responde rápido.** Uma API permite buscar eventos por categoria, status, período e proximidade de um ponto, ver
   os detalhes e o histórico de um evento, e perguntar "o que está afetando esta área agora?".

Exemplos de uso:

- Uma ONG cadastra reservas indígenas e unidades de conservação e vê na hora quais estão com incêndios ativos por perto.
- Uma empresa de logística cadastra rotas e centros de distribuição e é avisada quando uma tempestade se aproxima.
- Uma prefeitura ou seguradora consulta quais eventos estão a menos de 200 km de um município.

Este repositório é o MVP: a API e o motor de sincronização e cruzamento. Alertas (e-mail/webhook), um mapa e
áreas com formato de polígono são evoluções naturais (veja *Próximos passos*).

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
# Mesma suíte contra PostgreSQL
PULSE_TEST_POSTGRES="Host=localhost;Username=postgres;Password=postgres" dotnet test
```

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
    Persistence/                  DbContext, conversores e índices
    Sync/                         EventSyncService (um ciclo) + EonetSyncWorker (BackgroundService)
    Impacts/                      ImpactMatcher (persiste as correspondências)
    Queries/                      Lado de leitura com cache, AreaService, DTOs
    Observability/                Métricas
  PlanetaryPulse.Api/             Minimal APIs, validação, ProblemDetails, OpenAPI, /metrics, /health
    wwwroot/                      Painel web: index.html, css/, js/ (app, api, tesseract) e vendor/ (globe.gl, texturas, fontes)
tests/PlanetaryPulse.Tests/       Domínio, normalizador e testes de API ponta a ponta (EONET falsa)
```

## Endpoints

| Método | Rota | Descrição |
|---|---|---|
| GET | `/api/v1/events` | Busca paginada. Filtros: `category`, `status` (`open`/`closed`/`all`), `from`, `to`, `lat`+`lon`+`radiusKm`, `page`, `pageSize` (≤ 100) |
| GET | `/api/v1/events/map` | Todos os eventos filtrados em formato compacto, sem paginação (usado pelo globo; até 20.000 pontos) |
| GET | `/api/v1/events/{id}` | Detalhes, fontes, geometrias (GeoJSON, `[lon, lat]`) e histórico de atualizações |
| POST | `/api/v1/monitored-areas` | Cadastra área (`name`, `kind`, `latitude`, `longitude`, `radiusKm`) e já cruza com os eventos abertos |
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
  As áreas aparecem como círculos, em laranja e pulsando quando há impacto. Dentro de uma área, "Remover área" a exclui (pede confirmação).
- **Tesseract: navegação temporal.** Um hipercubo 4D girando em tempo real (projeção 4D → 3D → 2D desenhada em
  canvas) é o controle da linha do tempo. Arraste o controle para escolher um momento, e o globo passa a mostrar
  os eventos ativos naquela data, dentro da janela escolhida (7, 30 ou 90 dias). O ▶ percorre todo o histórico,
  e a rotação do hipercubo acompanha o tempo. "Agora" volta ao modo ao vivo.
- **Barra superior:** status da última sincronização com a EONET (atualizado a cada 30 s; o globo recarrega
  sozinho quando um novo ciclo termina), relógio UTC e link para a documentação da API.

## Sincronização

A cada `Sync:Interval` (padrão 15 min, e uma vez na partida) o worker:

1. Busca `status=open` e `status=closed&days={Sync:ClosedLookbackDays}` (padrão 30) em paralelo.
2. Normaliza: categoria EONET → categoria do domínio (ex.: `seaLakeIce` e `snow` → `ice-snow`), coordenadas
   `[lon, lat]` → `GeoCoordinate` validada, polígono usa o anel externo. Eventos sem geometria válida são descartados e contados.
3. Faz upsert em lotes. `NaturalEvent.Apply` compara com o estado salvo e devolve o que mudou
   (nova geometria, magnitude, encerramento, reabertura, detalhes), registrando cada mudança no histórico.
4. Para cada evento criado ou com mudança espacial/de status, reavalia o cruzamento com as áreas.
5. Grava um `SyncRun` (auditoria) e invalida o cache por tag.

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

Busca por proximidade: pré-filtro por *bounding box* nas colunas indexadas `LatestLatitude/LatestLongitude`
(com suporte a caixas que cruzam o antimeridiano), seguido do Haversine exato em memória.

## Banco de dados

`Database:Provider` = `Sqlite` (padrão) ou `Postgres`, connection string em `ConnectionStrings:Pulse`.
Índices: `(Status, Category, LastObservedAt)`, `LastObservedAt`, `(LatestLatitude, LatestLongitude)` nos eventos;
`(EventId, ObservedAt)` único nas geometrias; `(AreaId, EventId)` único e `(AreaId, IsActive, Severity)` nas correspondências.

## Cache, resiliência e métricas

- **Cache:** `HybridCache` para buscas, detalhes, catálogo e impactos, com tags (`events`, `catalog`, `areas`, `impacts`).
  O sync invalida `events`/`catalog`/`impacts` ao concluir; cadastrar área invalida `areas`/`impacts`.
  Registrar um `IDistributedCache` (ex.: Redis) liga o L2 distribuído sem mudar código.
- **Resiliência:** `AddStandardResilienceHandler` no cliente da EONET (rate limiter, timeout total, retry
  exponencial com jitter, circuit breaker, timeout por tentativa), configurável em `Eonet:*`.
- **Métricas** em `/metrics`: `eonet_events_upserted_total{operation,category}`, `area_impacts_matched_total{severity}`,
  `eonet_sync_runs_total{outcome}`, `eonet_events_rejected_total`, `eonet_sync_duration_seconds`, além das métricas HTTP do ASP.NET Core.

## C# 15 no código

- **Hierarquia `closed`:** `GeoShape` (`PointShape`, `LineShape`, `PolygonShape`): `switch` exaustivos sem `default`.
- **Union types:** `NormalizationResult(EventSnapshot, RejectedEvent)`, `SearchValidation`, `CreateAreaValidation`.
- **Extension members** (C# 14): `changes.AffectsImpacts` em `EventChanges`.

## Próximos passos sugeridos

- PostGIS (`geography` + índice GiST, `ST_DWithin`/`ST_Distance`) no lugar do pré-filtro por caixa + Haversine,
  e áreas como polígono/linha (rotas) além de raio.
- EF Core migrations no lugar de `EnsureCreated`.
- Lock distribuído (ou `SELECT … FOR UPDATE`) se a API rodar com várias réplicas; hoje o `WriteGate` serializa só dentro do processo.
- Enriquecimento opcional com NASA POWER (clima do ponto) e camadas GIBS.
- Painel: edição de áreas, alertas (e-mail/webhook) e camadas GIBS sobre o globo.
