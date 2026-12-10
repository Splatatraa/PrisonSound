# Validation locale de Sound Prison Studio

## Caverne avec casse des cercles

Le prototype `outputs/caverne-casse-finale` démarre avec un mur fermé. La rotation de deux fentes crée progressivement une seule ouverture dans le mur visible. La bille brise les trois cercles à 4,198 s, 11,473 s et 11,944 s. Le zoom reste fixe pendant toute la vidéo et la caméra se déplace pour garder la bille dans le cadre.

Le solveur et le rendu utilisent la même intersection angulaire. Le test vérifie l’ouverture à la jonction des angles ±π et confirme que la bille peut revenir dans la zone d’un cercle cassé sans rebondir sur son ancien emplacement. Le rejeu v4 enregistre les trois franchissements et le décompte de 3 à 0. Les anciens formats de rejeu restent lisibles.

## Prototype Caverne

Le prototype `outputs/prototype-caverne-final` utilise *Violet Release*, trois anneaux physiques et 5 000 stries procédurales. Les ouvertures sont visibles dès le début. La bille rate trois passages, traverse quatre fois un anneau intermédiaire et revient deux fois vers l’intérieur. La dernière traversée à 11,925 s laisse 2,075 s avant la coupe.

- L’export a passé le décodage intégral à 1080 × 1920 et 60 images par seconde. Il contient 840 images et un master de 672 000 échantillons par canal. Le niveau AAC mesuré atteint −13,64 LUFS et −1,55 dBTP.
- Les trois écoutes comparatives utilisent le même rejeu à 260, 330 et 450 Hz. Le test PCM vérifie le retour au filtrage après un rebond et la restitution exacte du signal source à la fin de la transition, avec les effets coupés.
- Les tests couvrent les collisions sur ouverture mobile, les trajets près de ±π, les passages ratés, le rebond sur l’anneau suivant et le retour. La recherche d’une minute a donné la même sélection avec un et quatre workers sur un repère de test à 52 s. Le fichier du titre connu reste nécessaire pour produire l’export final. L’écoute sur téléphone reste à faire.

## Refonte à bandes

La démo `outputs/prison-bandes-finale` utilise six bandes et 5 000 couches sur la composition originale **Violet Release**. Les sorties temporaires du rejeu se situent à 4,526 s, 15,022 s, 25,922 s, 34,808 s et 46,495 s. Chacune revient à l’état enfermé. La sortie définitive a lieu à 56,003 s, ce qui laisse environ neuf secondes de morceau clair.

La simulation est à 240 Hz. La porte choisit son angle à partir d’un calcul de trajectoire effectué sur une copie de la scène, puis la bille suit ses collisions dans la scène réelle. Le compteur baisse après fermeture derrière la bille. Un retour annule le passage provisoire. Le shader utilise les courbes d’ouverture du rejeu, réagit aux graves du morceau et propage la lumière depuis les franchissements réels.

- Les tests vérifient cinq fermetures, l’absence d’intersection sur le rejeu échantillonné, l’intervalle radial réservé pendant le mouvement de fermeture, un passage raté et un retour qui conserve le compteur. Le test audio vérifie l’atténuation des aigus, la présence du grave, les deux états temporaires et l’égalité exacte avec le signal source après la finale lorsque les effets sont coupés.
- Les trois profils de mur partagent le même extrait et la même position de lecture. Dans `outputs/comparatif-bandes`, `avant.mp4` est un extrait de Violet Release, `apres/sound-prison.mp4` montre les deux cycles du prototype et `sans-onde/sound-prison.mp4` conserve le même rejeu en réduisant l’onde de propagation. Les comparaisons audio sont dans `audio`.
- L’essai à 20 000 couches utilise la même seed et les mêmes événements que le prototype à 5 000 couches. Les deux exports durent 12 s en 1080 × 1920 à 60 FPS. Sur la partie haute des images décodées, hors compteur, la similarité SSIM atteint 0,989. Le preset livré garde 5 000 couches. Le calcul à 105 000 couches fait partie du benchmark physique.
- Le contrôle automatique de la synchronisation H.264/AAC et le scénario de reprise après interruption restent valides. Une écoute en groupe sur téléphone et une comparaison de rétention après publication restent à réaliser.

**Choix musical.** Le classement Tokchart France du 9 décembre 2026 propose notamment « Dedans » de L2B, « House Dog » de Tropixk et « Boom Clap » de Charli XCX comme candidats de familles différentes. La démo repose sur l’original du studio, disponible pour les tests. Les trois titres connus restent à comparer sur des fichiers autorisés. [Tokchart France](https://tokchart.com/fr/musique-tiktok) · [Utilisation commerciale de la musique sur TikTok](https://support.tiktok.com/en/business-and-creator/creator-and-business-accounts/commercial-use-of-music-on-tiktok)

## Démo Violet Release

| Mesure | Résultat |
|---|---:|
| Résolution, cadence | 1080 × 1920, 60 FPS constants |
| Durée, images décodées | 65,000 s, 3 900 images |
| Images consécutives identiques | 0 sur l’analyse des images décodées |
| Encodage | H.264 High, yuv420p BT.709, AAC stéréo 48 kHz |
| Master PCM | 3 120 000 échantillons par canal |
| Niveau AAC décodé | −13,99 LUFS, −1,76 dBTP |
| Premier franchissement | 3,745 s |
| Évasion finale | 56,264 s |
| Anneaux | 24 au départ, 20 franchissements, 4 retraits par chaîne |
| Capture, encodage et validation | 110,9 s |

Le dossier de démo rassemble le MP4, le master WAV, sept captures, le manifeste et le rejeu complet. La mire de resynchronisation couvre trois repères sur 65 secondes et passe la tolérance d’une image.

## Application et production

- La campagne physique de **5 000 seeds** couvre les sept variantes. Les 5 000 exécutions ont passé les invariants testés. Les cas déterministes ont également été vérifiés avec un et quatre workers.
- Le preset de test à **5 000 anneaux** a produit un export distinct de 65 secondes à 360 × 640 et 30 FPS. Son rejeu contient tous les franchissements réels. Cette configuration sert à mesurer la densité et le compteur.
- Le lot de **10 vidéos de 65 secondes** a produit dix MP4 décodables et validés, à 270 × 480 et 30 FPS. Un test dédié a interrompu un rendu, repris son rejeu puis vérifié que le fichier terminé était réutilisé.
- Le lot de charge a terminé **100 exports de 2 secondes** à 144 × 256 et 24 FPS, avec un manifeste et une validation par vidéo. Il couvre le fonctionnement du lot et l’accumulation des exports.
- Le paquet portable Windows x64 inclut Godot, le runtime .NET, la CLI et les exécutables FFmpeg/FFprobe. Son ouverture et un export ont été testés sur la machine cible. Les captures en flux et en séquence PNG ont toutes deux produit un MP4 valide. L’encodage NVENC a passé le même essai court.

## Choix confirmés et limites mesurées

Sur l’essai court de 240 images à 540 × 960, les temps de rendu et de validation ont été de 9,36 s en Compatibility, 9,04 s en Mobile et 11,87 s en Forward+. Le preset courant conserve Compatibility, le flux brut par pipe et x264. Les arcs sont tracés avec Godot Canvas et un niveau de détail radial. Le rendu procédural et les effets GPU utilisent les paramètres physiques du rejeu.

Le studio persiste ses tâches avec SQLite fourni par Windows. Les premières compositions utilisent le synthétiseur local, avec export des pistes séparées. LMMS et Gemini restent des outils d’atelier facultatifs.

La recette sur plusieurs téléphones et auprès d’auditeurs, un essai d’installation sur une seconde machine Windows, et la validation de lots de 50 ou 100 vidéos de 65 secondes en 1080 × 1920 restent à effectuer.
