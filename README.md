# Sound Prison Studio

Studio Windows local pour produire des vidéos de billes musicales. La simulation tourne à 240 Hz et alimente le rendu Godot et le mixage à 48 kHz à partir du même rejeu.

La variante **Caverne** fait tourner des anneaux compacts. Le recouvrement des fentes dessine un seul passage. Un anneau éclate après le franchissement complet, puis le compteur indique ce qu’il reste à franchir. Le cadrage commence près de la bille et la suit avec une échelle fixe. Le morceau s’éclaircit au passage et s’assourdit au blocage. Les nouveaux rejeux **Caverne** utilisent le format v4, compatible à la lecture avec les exports des versions précédentes.

## Utiliser le studio

Ouvrir **Sound Prison Studio.exe** dans le dossier portable, ou lancer ces commandes depuis le projet.

```powershell
.\tools\build.ps1 -Setup
.\soundprison.ps1 studio
```

Dans **Création**, choisir une variante puis cliquer sur **Chercher et prévisualiser**. Dans **Audio**, choisir une composition locale ou importer une piste et renseigner ses droits. Les repères du morceau sont modifiables dans l’éditeur. **Graphismes** permet de modifier l’apparence en conservant la trajectoire validée. **Exporter le rejeu affiché** utilise exactement cette trajectoire. Les commandes de **Lots** démarrent, suspendent et reprennent une file d’exports.

Les exports sont créés dans `outputs/` par défaut. Garder l’exécutable, son dossier .NET et le dossier `tools` ensemble pour utiliser le package portable.

## Commandes

```powershell
.\soundprison.ps1 doctor
.\soundprison.ps1 demo --variant Cavern --duration 14 --output outputs/prototype-caverne
.\soundprison.ps1 audition --replay outputs/prototype-caverne/sound-prison.replay.json --output outputs/prototype-caverne/ecoutes
.\soundprison.ps1 demo --variant Bands --layers 5000 --wall Marked --output outputs/nouvelle-prison
.\soundprison.ps1 demo --variant Bands --duration 12 --wall Marked --output outputs/prototype
.\soundprison.ps1 audition --replay outputs/prototype/sound-prison.replay.json --output outputs/ecoute
.\soundprison.ps1 benchmark --variant Bands --output outputs/benchmark-bandes.json
.\soundprison.ps1 search --candidates 1000 --output outputs/search.json
.\soundprison.ps1 simulate --spec presets/violet-release.json --output outputs/reproduction.replay.json
.\soundprison.ps1 render --replay outputs/reproduction.replay.json --output outputs/reproduction
.\soundprison.ps1 batch --count 10 --candidates 1000 --theme rotate --output outputs/serie
.\soundprison.ps1 resume --job outputs/serie/job.json
.\soundprison.ps1 compose --style MelodicHouse --stems --output outputs/morceau
.\soundprison.ps1 validate --input outputs/violet-release/sound-prison.mp4
.\soundprison.ps1 benchmark --output outputs/benchmark.json
```

- **Recherche** — La seed détermine les candidats. Un preset strict recherche le premier franchissement et la finale dans leurs fenêtres. Le mode `--relaxed` conserve l’exigence d’évasion finale. Ajouter `--no-final` avec `--relaxed` pour accepter des trajectoires sans évasion finale.
- **Musique importée** — Utiliser `--source`, `--offset` et `--rights` pour le fichier, le départ en secondes et les droits. `--monetized` exige la documentation des droits de modification et de monétisation. `--beats` prend un tableau JSON de repères avec `time`, `strength` et `label`.
- **Reprise** — Conserver `job.json`, la base et les rejeux dans le dossier du lot. Les vidéos déjà validées sont réutilisées. Une vidéo interrompue en cours de capture redémarre avec son rejeu enregistré.
- **Publication** — `stats --manifest <manifeste> --input <mesures.json>` associe vues, temps moyen, complétion, partages, commentaires, enregistrements et, le cas échéant, revenus et courbe de rétention. Utiliser une fraction de 0 à 1 pour `completion`. `stats --library outputs --output outputs/comparaison.json` regroupe les résultats par variante, palette et filtre.

## Développer et vérifier

```powershell
.\tools\build.ps1
& .\.tools\dotnet\dotnet.exe .\tests\SoundPrison.Tests\bin\Release\net10.0\SoundPrison.Tests.dll --stress --media
.\tools\build.ps1 -Setup -Package
```

Le projet utilise Godot 4.7.2 .NET, le SDK .NET 10.0.200, FFmpeg/FFprobe 9.1 et SQLite fourni par Windows. Les tests incluent les collisions continues, 5 000 seeds, le PCM et une mire de synchronisation H.264/AAC à trois points sur 65 secondes. `outputs/benchmark.json` contient les temps mesurés pour 24 à 5 000 anneaux. Les notices et sources des composants externes sont recensées dans [THIRD-PARTY.md](docs/THIRD-PARTY.md).

Pour l’export **Caverne** d’une minute, importer le morceau retenu. Choisir le début de l’extrait pour placer une entrée de refrain entre 51 et 53 secondes. Le champ **Refrain dans l’extrait** correspond à ce repère mesuré à partir du début de la vidéo. En CLI, l’équivalent est `--release-at`.

```powershell
.\soundprison.ps1 demo --variant Cavern --duration 60 --seed 10433 --source 'D:\Musique\titre.wav' --offset 10.25 --release-at 52 --output outputs/caverne-60
```

Le prototype de 14 secondes accompagné de *Violet Release* se trouve dans `outputs/caverne-casse-finale`. Le dossier contient le MP4, le WAV, les captures, le manifeste et le rejeu. Les trois profils à 260, 330 et 450 Hz se comparent avec la commande `audition`. La démo **Prison à bandes** se trouve dans `outputs/prison-bandes-finale`, et la première **Violet Release** dans `outputs/violet-release`. Voir le [rapport de validation](docs/VALIDATION.md).
