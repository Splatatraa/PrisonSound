# Composants externes

- **Godot Engine 4.7.2 .NET**, MIT. Les notices du moteur sont publiées sur [godotengine.org/license](https://godotengine.org/license/). Les modèles Windows proviennent des [archives Godot](https://godotengine.org/download/archive/4.7.2-stable/).
- **.NET 10**, principalement MIT. Sources et notices dans le dépôt [dotnet/runtime](https://github.com/dotnet/runtime).
- **FFmpeg 9.1 Essentials pour Windows**, fourni par [gyan.dev/ffmpeg/builds](https://www.gyan.dev/ffmpeg/builds/). La version Essentials active GPL pour ses composants dont x264. Voir [FFmpeg Legal](https://ffmpeg.org/legal.html), [les sources de FFmpeg 9.1](https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz) et [le build Windows](https://www.gyan.dev/ffmpeg/builds/). Les notices du binaire téléchargé accompagnent le build local. Avant de redistribuer un binaire au public, vérifier la mise à disposition du code source correspondant et des composants réellement compilés.
- **Windows SQLite**, utilisé depuis la bibliothèque native livrée avec Windows, avec [SQLite dans le domaine public](https://www.sqlite.org/copyright.html).

Les effets visuels et la composition de la démo sont générés par le projet. Bahnschrift et Segoe UI sont utilisées via les polices système quand elles sont installées. L’application utilise la police de secours de Godot si nécessaire.
