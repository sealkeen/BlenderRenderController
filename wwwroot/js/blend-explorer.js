(() => {
    const modal = document.getElementById('blendExplorer');
    if (!modal) return;

    const byId = id => document.getElementById(id);
    const openButton = byId('openBlendExplorer');
    const closeButton = byId('closeBlendExplorer');
    const upButton = byId('blendExplorerUp');
    const rootsElement = byId('blendExplorerRoots');
    const directoriesElement = byId('blendExplorerDirectories');
    const filesElement = byId('blendExplorerFiles');
    const pathElement = byId('blendExplorerPath');
    const statusElement = byId('blendExplorerStatus');
    const loadButton = byId('blendExplorerLoad');
    let currentPath = null;
    let parentPath = null;
    let selectedFile = null;
    let isImporting = false;

    const setStatus = message => { statusElement.textContent = message; };
    const setBusy = busy => {
        isImporting = busy;
        modal.classList.toggle('blend-explorer--busy', busy);
        closeButton.disabled = busy;
        upButton.disabled = busy || !parentPath;
        loadButton.disabled = busy || !selectedFile;
        openButton.disabled = busy;
    };
    const refreshConfirmation = event => {
        if (!isImporting) return;
        event.preventDefault();
        event.returnValue = 'Blender is reading the selected project. Leaving now may interrupt the operation.';
        return event.returnValue;
    };
    const mountRefreshConfirmation = () => window.addEventListener('beforeunload', refreshConfirmation);
    const unmountRefreshConfirmation = () => window.removeEventListener('beforeunload', refreshConfirmation);

    async function readJson(response) {
        const body = await response.json().catch(() => ({}));
        if (!response.ok) throw new Error(body.message || `Request failed (${response.status}).`);
        return body;
    }

    function makeEntryButton(entry, type) {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = `blend-explorer__entry blend-explorer__entry--${type}`;
        button.textContent = entry.name;
        button.title = entry.path;
        button.addEventListener('click', () => {
            if (type === 'directory') browse(entry.path);
            else {
                selectedFile = entry.path;
                loadButton.disabled = isImporting;
                for (const item of filesElement.querySelectorAll('.blend-explorer__entry'))
                    item.classList.toggle('blend-explorer__entry--selected', item === button);
                setStatus(`Selected: ${entry.name}`);
            }
        });
        return button;
    }

    async function browse(path) {
        setStatus('Reading directory…');
        selectedFile = null;
        loadButton.disabled = true;
        directoriesElement.replaceChildren();
        filesElement.replaceChildren();
        try {
            const listing = await readJson(await fetch(`/BlendExplorer/browse?path=${encodeURIComponent(path)}`, { cache: 'no-store' }));
            currentPath = listing.currentPath;
            parentPath = listing.parentPath;
            pathElement.textContent = currentPath;
            upButton.disabled = !parentPath || isImporting;
            for (const directory of listing.directories ?? []) directoriesElement.append(makeEntryButton(directory, 'directory'));
            for (const file of listing.blendFiles ?? []) filesElement.append(makeEntryButton(file, 'file'));
            if (!listing.directories?.length) directoriesElement.textContent = 'No folders';
            if (!listing.blendFiles?.length) filesElement.textContent = 'No .blend files';
            setStatus(`${listing.directories?.length ?? 0} folders · ${listing.blendFiles?.length ?? 0} blend files`);
        } catch (error) {
            setStatus(error.message);
            pathElement.textContent = path;
        }
    }

    async function showExplorer() {
        modal.hidden = false;
        modal.setAttribute('aria-hidden', 'false');
        document.body.classList.add('blend-explorer-open');
        rootsElement.replaceChildren();
        setStatus('Loading available locations…');
        try {
            const roots = await readJson(await fetch('/BlendExplorer/roots', { cache: 'no-store' }));
            for (const root of roots) {
                const button = document.createElement('button');
                button.type = 'button';
                button.className = 'blend-explorer__root';
                button.textContent = root.name;
                button.title = root.path;
                button.addEventListener('click', () => browse(root.path));
                rootsElement.append(button);
            }
            if (roots.length) await browse(roots[0].path);
            else setStatus('No browsable locations were found.');
        } catch (error) { setStatus(error.message); }
    }

    function hideExplorer() {
        if (isImporting) return;
        modal.hidden = true;
        modal.setAttribute('aria-hidden', 'true');
        document.body.classList.remove('blend-explorer-open');
    }

    async function importSelected() {
        if (!selectedFile || isImporting) return;
        setBusy(true);
        mountRefreshConfirmation();
        setStatus('Blender is loading the .blend file and reading the active scene output path. Please wait…');
        try {
            const response = await fetch('/BlendExplorer/import', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ blendFilePath: selectedFile })
            });
            const result = await readJson(response);
            setStatus(`Loaded ${result.importedCount} render result(s) from ${result.outputDirectory}`);
            unmountRefreshConfirmation();
            setBusy(false);
            const url = new URL('/RenderResults', window.location.origin);
            url.searchParams.set('scene', result.scene);
            window.location.assign(url.toString());
        } catch (error) {
            unmountRefreshConfirmation();
            setBusy(false);
            setStatus(error.message);
        }
    }

    openButton.addEventListener('click', showExplorer);
    closeButton.addEventListener('click', hideExplorer);
    modal.querySelector('[data-blend-close]').addEventListener('click', hideExplorer);
    upButton.addEventListener('click', () => { if (parentPath) browse(parentPath); });
    loadButton.addEventListener('click', importSelected);
    document.addEventListener('keydown', event => {
        if (modal.hidden) return;
        if (event.key === 'Escape') {
            event.preventDefault();
            hideExplorer();
        }
    });
})();
