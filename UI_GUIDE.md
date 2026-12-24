# 画面（UI）を作る人への説明

ルール、NPC、文言、保存はすべて `Rules/` にあります。画面はそれを表示し、操作を渡すだけにしてください。
端末で遊べる見本が `Play/Program.cs` にあります。迷ったら、まずこれを読んでください。

## 組み込み
- Godot 4 の .NET 版を使い、ゲーム側の `.csproj` から `Rules/Rules.csproj` を参照します。
  ```xml
  <ProjectReference Include="../Rules/Rules.csproj" />
  ```
- `Rules` は .NET 8 向けで、Godot には依存しません。
- Godot 側の `TargetFramework` は、使う版に合わせます。Godot 4.4 は `net8.0`、Godot 4.8 は `net10.0` が必要です（その版の .NET SDK も必要）。どちらからも `Rules`（net8.0）をそのまま参照できます。
- Godot のプロジェクトは `Rules/` と同じ階層の別フォルダー（例: `Game/`）に作ってください。上の階層に作ると、`Rules/` や `Tests/` のコードまで取り込まれ、二重定義になります。

## 必ず守ること
1. **表示には `match.View`（`PlayerView`）だけを使う。** `match.Game.Players` や `match.Game.Lanes` には相手の伏せカードの中身が入っています。`match.Game` で使ってよいのは `Over`、`Winner`、`Stalemate`、`Turn`、`Current`、`Log`、`Config` です。
2. **ルールを画面側に書かない。** できるかどうかは `WhyNot` に聞きます。
3. **価格、体力、名前、説明を画面に直接書かない。** `Data` と `Names` から読みます。数値は今後も変わります。
4. `View` はその時点の写しです。行動のたびに取り直してください。

## 1試合の流れ
```csharp
var match = new Match(Nation.Germany, seed: 123);   // 人がドイツ、NPCがソ連

// 人の手番（match.HumanTurn が true の間）
string? why = match.Try(new BuyCard(Card.Truck)); // null なら成功。失敗なら理由の文章が返り、状態は変わらない
match.Try(new EndTurn());

// NPCの手番。1回で1行動なので、間に演出や待ち時間を入れられる
while (match.StepNpc()) { /* 新しい出来事を表示する */ }

if (match.Game.Over) { /* match.Game.Winner。null なら引き分け */ }
```

## 操作
| 行動 | 意味 |
|---|---|
| `PlayCard(card, Lane, Trash, Gain)` | 手札の行動カードを使う。暗号解読、築城、攻勢は `Lane` が必要。再編は `Trash`（破棄する札）と `Gain`（得る札）が必要 |
| `BuyCard(card)` | 市場の札か、常設の輸送隊を買う |
| `Produce(type, lane, UseRail, UseDiscount, Overpay)` | 地上部隊を作る。`UseRail` は `View.RailReady`、`UseDiscount` は `View.DiscountReady` のときだけ使える。`Overpay` はどの部隊にも付けられる上乗せ額（0〜`Data.MaxBluff`） |
| `ProducePlane(type, Zone.Battlefield)` | 航空機を作り、空の戦線へ送る。戦闘機の価格は `View.FighterCost`（値引きがあるため） |
| `Recon(lane)` | 偵察。`View.CanRecon` のときだけ使える。戦線ごとの可否は `WhyNot` に聞く |
| `AirStrike(lane)` | 対地攻撃。`View.CanStrike` のときだけ使える |
| `DigTrench(lane, cell)` | 塹壕を掘る |
| `Transfer(fromLane, cell, toLane)` | 伏せた部隊を隣の戦線へ移す |
| `Relieve(lane)` | 前線とすぐ後ろの部隊を入れ替える |
| `FuelPush(lane)` | 燃料投入。その戦線をもう一度動かす |
| `Plan(main, kind)` | 作戦。主攻の戦線（-1 はなし）と種類（強襲、消耗、浸透）を伏せて選ぶ。`View.CanPlan` のときだけ使える。囮を作ってから選ぶと、その囮も気配を出す |
| `Guard(lane, counter)` | 敵の作戦への備えを伏せて選ぶ。`counter` が false なら予備、true なら反撃。`View.CanGuard` のときだけ使える |
| `EndTurn()` | 手番を終える |

- `match.WhyNot(action)`: できない理由（できるなら null）。ボタンを灰色にし、理由を吹き出しに出すのに使います。
- `match.LegalActions()`: いまできる行動の一覧。置ける場所を光らせるのに使います。上乗せは0だけを挙げます。
- 行動カードは、購入や生産などの**支出より前**にしか使えません。支出を始めるときに手札の行動カードが残っていれば、注意を出すと親切です。

## 盤面
- `View.Lanes[0..2]` が北方、中央、南方です。
- `Cells[0]` がドイツの一番奥、最後がソ連の一番奥です。人がどちらの国でも並びは変わりません。
- 各国の端の2マスは後方基地で、奪われません。その内側の1マスが首都です（マス数は `match.Game.Config.Reserve`）。
- `CellView.Mine` は自分の領土か、`Unit` は部隊、`Durability` は耐久、`Trench` は塹壕の有無です。
- **`Unit.Type` が null なら、敵の伏せカードです。** `Unit.BornTurn`（作られたターン）は表示してかまいません。
- 自分の部隊で `Unit.Revealed` が true なら、相手にも正体が見えています。印を付けると役立ちます。
- 敵の気配は `View.EnemySigns`、敵に見えている自分の気配は `View.MySigns` です（どちらも戦線ごと）。気配は主攻か囮のどちらかで、区別できないことがこのゲームの山場なので、目立たせてください。
- 自分が伏せた主攻は `View.MyMain` と `View.MyKind`、備えは `View.MyGuard` と `View.MyCounter`、次の作戦ターンは `View.NextPlanTurn` です。敵の主攻は見えません（`EnemyMain` と `EnemyKind` は検証用で、常に -1 と null）。作戦や予備を選ばずにターンを終えようとしたら、注意を出すと親切です。
- `LaneView.EnemyPinned` が true なら、浸透で敵の次の前進を止めています。
- `Landing` は新しい部隊が届くマス、`RailLanding` は鉄道輸送のときに届くマスです（-1 なら空きなし）。
- 空の戦線は `View.Sky` が制空権の段階です（-2〜2。正なら自分が優勢）。`View.MyPlanes` と `View.EnemyPlanes` は先頭から順に並び、まだ公開されていない敵機は `Type` が null です。
- `MovePlane` と、`PlaneView` の `Zone`、`Lane` は旧ルール（`Config.SkyLane = false`）用です。

- 期限は `View.JudgeTurn`（0なら無効）、領土の差は `View.Lead`（正なら自分が多い）です。期限を過ぎると領土の多い側が勝つので、残りターンと差をいつも見えるようにしてください。`View.Finale` が true の間は燃料投入が半額です（`View.FuelCost` に反映済み）。
- 領土判定で決着したときは、`EventKind.GameWon` の `Amount` が 1 です。

## 推理のための情報
このゲームの核は、伏せカードの推理です。次の情報は、いつでも見られるようにしてください。
- `View.EnemyReports`: 敵がターンごとに使った、地上部隊の合計額と数（上乗せも含む）
- `View.EnemyPurchases`: 敵が市場で得た札
- 伏せカードの `BornTurn` を同じターンの `EnemyReports` と並べて見せると、「このカードは5〜8コインの何か」と考えられます。ただし上乗せがあるため、実際の価格はそれより安いこともあります。

## 演出
`match.Game.Log` に、公開してよい出来事が順に追加されます。前回読んだ位置を覚えておき、その後ろを順番に再生してください。種類は `EventKind` に説明があります。

ログには戦闘の結果だけが入り、部隊の前進や伏せカードの配置は入りません。これらは、行動の前後の `View` を比べて動かしてください。

## 名称
- `Names.Of(unit, side)`: 国ごとの部隊名（中戦車なら、ドイツは「IV号戦車」、ソ連は「T-34」）
- `Names.Kind(unit)`: 国によらない分類名（「中戦車」）。相性がわかるよう、部隊名と一緒に出してください。
- `Names.Of(kind)`、`Names.Describe(kind)`、`Names.OfGuard(counter)`、`Names.DescribeGuard(counter)`: 作戦と備えの名前と説明文
- `Names.Of(card)`、`Names.Describe(card)`、`Names.Describe(unit)`: 名前と説明文

## 保存
`match.Save()` は文字列を返し、`Match.Load(text)` で再開できます。保存データには両者の全情報が入っています。
ルールや数値が変わると、古い保存データは再現できず、読み込みで例外になることがあります。

## 画面に必要なもの
1. 3本の戦線（各12マス）。部隊、体力、耐久、塹壕、現在の境界
2. 手札、コイン、残りの行動回数、人的資源（両国）
3. 市場の5枚と、常設の輸送隊
4. 生産（地上、航空）と命令（転進、交代、塹壕、燃料投入）
5. 空の戦線。制空権の段階、双方の航空機の列と体力、偵察と対地攻撃
6. 敵の公開情報と、出来事の記録
7. ターン終了、保存、再開
