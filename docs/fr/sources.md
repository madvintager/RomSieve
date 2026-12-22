# Sources

La source est le dossier de vos fichiers non triés : ROMs, images disques, archives ZIP / 7z / RAR... Elle se choisit
dans le cadre **Source** de l'étape **Collection**, avec **Parcourir...**. Plusieurs dossiers peuvent être triés ensemble,
comme une seule collection.

## Lecture de la source

* Laissez *Scanner récursivement les sous-dossiers* coché pour inclure les sous-dossiers de la source.
* Les fichiers des archives ZIP, 7z et RAR sont identifiés sans rien extraire : voir
  [Archives](naming-conventions-and-dats.md#archives).
* Le bouton **Options avancées**, à droite de *Scanner récursivement les sous-dossiers*, règle l'identification : voir
  [Options avancées](settings-and-profiles.md#options-avancees).

## Fichiers que RomSieve ne lit pas

* Les dossiers et fichiers du système (corbeilles, `System Volume Information`, `Thumbs.db`...) sont ignorés.
* Les dossiers illisibles et les liens vers un dossier sont passés, et le journal les signale : voir
  [Dépannage](troubleshooting.md#dossiers-illisibles-ignores-ou-liens-vers-un-dossier-non-suivis).
* Les [fichiers en cours de téléchargement](torrents.md#trier-les-fichiers-recus) sont laissés hors de l'analyse.

## Plusieurs sources

Une collection répartie sur plusieurs dossiers (plusieurs disques, un NAS, un dossier de téléchargements récents, une
ancienne collection à fusionner) se trie en une seule fois : cliquez sur **Ajouter une source…**, dans le cadre
**Source**, et choisissez un ou plusieurs dossiers, ou déposez-les sur le cadre depuis l'explorateur de fichiers.
**Parcourir...** accepte aussi plusieurs dossiers : choisis ensemble, ils prennent la place de la source, à son rang et
dans leur ordre.

Dès deux sources, le champ devient une liste numérotée, qui montre cinq lignes entières et défile au-delà, une ligne à
la fois : la page ne s'allonge pas. **Parcourir...** reste à sa place et change le dossier de la ligne sélectionnée.
Les boutons sous lui agissent aussi sur la ligne sélectionnée : ▲ et ▼ changent son rang, ✕ la retire (aussi
**Ctrl+↑**, **Ctrl+↓** et **Suppr**). Un double-clic, **F2**, **Entrée** ou **Modifier le chemin** dans le menu
contextuel transforme la ligne en champ, pour taper ou coller un chemin : **Entrée** le garde, comme un clic ailleurs,
et **Échap** l'abandonne. **Ctrl+V** dans la liste ajoute les dossiers copiés dans l'explorateur de fichiers, ou les
chemins d'un texte copié, un par ligne. Un ⚠ marque une source que le tri refuserait (introuvable, ou située dans une
autre), avec la raison en infobulle.

![Le cadre Source avec trois sources](../images/fr/collection_sources.png)

Toutes les sources sont triées ensemble, comme si elles étaient les sous-dossiers d'un même dossier, dans leur ordre :

* le 1G1R choisit la meilleure version de chaque jeu parmi toutes les sources, et un fichier présent dans deux sources
  n'est écrit qu'une fois ;
* un set multi-disques se complète d'une source à l'autre, et un set MAME présent dans deux sources est pris dans la plus
  complète ;
* la Miss List, le fixdat, le DAT de votre collection et les statistiques portent sur l'ensemble.

L'ordre des sources ne passe jamais avant un critère du 1G1R : il ne départage que des copies d'un même fichier, dont la
première trouvée est gardée. Les options du tri (scan récursif, DAT, convention, filtres) valent pour toutes les sources.

RomSieve ne trie pas tant qu'une source est introuvable (un disque débranché, un partage inaccessible) : le 1G1R
choisirait sinon parmi une collection incomplète, sans le dire. Il refuse aussi deux fois la même source, et une source
située dans une autre quand le scan est récursif, car ses fichiers seraient analysés deux fois.

## Un torrent à la place de la source

Des fichiers que vous n'avez pas encore téléchargés ? Avec un DAT, **Ouvrir un torrent…**, dans le cadre **Source**,
montre d'abord les jeux d'un torrent, pour ne télécharger que ceux que vous garderez : voir [Torrents](torrents.md).
