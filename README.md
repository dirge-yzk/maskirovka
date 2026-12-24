# マスキロフカ（Maskirovka）

独ソ戦を題材にした、1対1のターン制ゲーム。前線より後ろは見えない。本国でデッキを育てて生産し、伏せた部隊を3本の戦線へ送り、相手の首都を目指す。

現在はルールとNPCの検証版で、画面は未実装。C#（.NET 8）で書かれ、名前空間は `FogFront`。

- `Rules/` ルール本体とNPC。Godotに依存しない。NPCは `PlayerView`（見えてよい情報）だけを使う
- `Sim/` NPC同士の自動対戦と学習
- `Play/` 端末でNPCと対戦する簡易版
- `Tests/` ルールのテスト
- `RULES.md` 現在のルール
- `UI_GUIDE.md` 画面を作る人への説明
- `npc_weights.txt` 自己対戦で鍛えたNPCの重み

```
dotnet test Tests
dotnet run --project Play -c Release -- 独                                  # 遊ぶ（独 または ソ）
dotnet run --project Sim -c Release -- report 300 npc_weights.txt           # 勝率、逆転率、各要素の影響
dotnet run --project Sim -c Release -- sweep 200 npc_weights.txt            # 耐久と人的資源の比較
dotnet run --project Sim -c Release -- why 400 npc_weights.txt              # 優劣がいつ開くか
dotnet run --project Sim -c Release -- length 300 npc_weights.txt           # 収入と燃料投入が、試合の長さに与える影響
dotnet run --project Sim -c Release -- fog 1000 npc_weights.txt             # 伏せカード、作戦、囮の価値
dotnet run --project Sim -c Release -- arena 200 重み1 重み2 ...             # 重みどうしの総当たり
dotnet run --project Sim -c Release -- train 120 出力 npc_weights.txt [see|blind|solo|ground]
```
`train` は時間で打ち切るため、結果は毎回変わる。`see` は霧の透視、`blind` は敵編成の無視、`solo` は比較用（条件そのまま）、`ground` は航空機を作らない側がどこまで対抗できるか。`report` と `train` は、`nodecoy` で囮を、`noplan` で作戦を、`nofeint` で気配を、`nobarrage` で砲兵の先制射撃を、`nodugin` で塹壕の砲撃軽減と対戦車砲の体力を、`nosky` で空の戦線を、`noflak` で対空射撃を、`nocover` で塹壕の対地軽減を、`nokinds` で作戦の種類を、`nojudge` で期限と決戦期を旧ルールに戻せる。`judge=60` のように期限のターンも変えられる。

`npc_weights.txt` は `Rules` に組み込まれる。鍛え直したら上書きしてビルドし直す。
