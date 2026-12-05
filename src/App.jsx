import {useCallback, useEffect, useMemo, useRef, useState} from 'react'
import {Theme} from '@astryxdesign/core/theme'
import {Layout, LayoutHeader, LayoutContent, HStack, VStack, StackItem} from '@astryxdesign/core/Layout'
import {TopNav} from '@astryxdesign/core/TopNav'
import {Card} from '@astryxdesign/core/Card'
import {SelectableCard} from '@astryxdesign/core/SelectableCard'
import {Grid} from '@astryxdesign/core/Grid'
import {Heading} from '@astryxdesign/core/Heading'
import {Text} from '@astryxdesign/core/Text'
import {Button} from '@astryxdesign/core/Button'
import {IconButton} from '@astryxdesign/core/IconButton'
import {Icon} from '@astryxdesign/core/Icon'
import {SegmentedControl, SegmentedControlItem} from '@astryxdesign/core/SegmentedControl'
import {Breadcrumbs, BreadcrumbItem} from '@astryxdesign/core/Breadcrumbs'
import {ProgressBar} from '@astryxdesign/core/ProgressBar'
import {TextInput} from '@astryxdesign/core/TextInput'
import {EmptyState} from '@astryxdesign/core/EmptyState'
import {StatusDot} from '@astryxdesign/core/StatusDot'
import {Divider} from '@astryxdesign/core/Divider'
import {
  Table,
  useTableSortable,
  useTableSortableState,
  proportional,
  pixel,
} from '@astryxdesign/core/Table'
import {useImperativeAlertDialog} from '@astryxdesign/core/AlertDialog'
import {ToastViewport, useToast} from '@astryxdesign/core/Toast'
import {
  Folder,
  File,
  FolderOpen,
  Trash2,
  RefreshCw,
  HardDrive,
  Sun,
  Moon,
  Search,
  Minus,
  Square,
  Copy,
  X,
  Info,
  Download,
} from 'lucide-react'
import {slateTheme} from './theme.js'

// Native WebView2 IPC bridge (zero HTTP server, zero ports)
let _rpcSeq = 0
const _pending = new Map()

if (typeof window !== 'undefined' && window.chrome?.webview) {
  window.chrome.webview.addEventListener('message', (ev) => {
    try {
      const msg = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data
      if (msg && msg.id && _pending.has(msg.id)) {
        const {resolve, reject} = _pending.get(msg.id)
        _pending.delete(msg.id)
        if (msg.error) reject(new Error(msg.error))
        else resolve(msg.result)
      }
    } catch {
      // ignore malformed messages
    }
  })
}

function nativeCall(cmd, args = {}) {
  if (window.chrome?.webview) {
    const id = ++_rpcSeq
    return new Promise((resolve, reject) => {
      _pending.set(id, {resolve, reject})
      window.chrome.webview.postMessage(JSON.stringify({id, cmd, args}))
    })
  }
  return Promise.reject(new Error('Native WebView2 host not connected'))
}

function fmtBytes(bytes) {
  if (!bytes || bytes <= 0) return '0 B'
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let i = 0
  let v = bytes
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024
    i++
  }
  return `${v >= 100 || i === 0 ? v.toFixed(0) : v.toFixed(1)} ${units[i]}`
}

function fmtDate(ts) {
  if (!ts) return '—'
  const d = new Date(ts * 1000)
  return d.toLocaleDateString(undefined, {year: 'numeric', month: 'short', day: 'numeric'})
}

function fmtAge(days) {
  if (days == null) return '—'
  if (days < 30) return `${days}d`
  const months = Math.floor(days / 30)
  if (months < 12) return `${months}mo`
  return `${(days / 365).toFixed(1)}y`
}

function isSameOrChild(candidate, target) {
  const c = (candidate || '').toLowerCase()
  const t = (target || '').toLowerCase()
  return c === t || c.startsWith(`${t}\\`)
}

function SlateWorkspace() {
  const showToast = useToast()
  const alert = useImperativeAlertDialog()

  const [theme, setTheme] = useState(() => localStorage.getItem('slate-theme') || 'dark')
  const [drives, setDrives] = useState([])
  const [isMaximized, setIsMaximized] = useState(true)
  const [hoveredWinBtn, setHoveredWinBtn] = useState(null)
  const [infoOpen, setInfoOpen] = useState(false)
  const [infoLinkHovered, setInfoLinkHovered] = useState(false)
  const [updateInfo, setUpdateInfo] = useState(null)
  const [checkingUpdate, setCheckingUpdate] = useState(false)
  const [installingUpdate, setInstallingUpdate] = useState(false)
  const infoWrapRef = useRef(null)
  const infoCloseTimerRef = useRef(null)
  const initialReadySentRef = useRef(false)
  const [recycleBin, setRecycleBin] = useState({size: 0, items: 0})
  const [isAdmin, setIsAdmin] = useState(false)
  const [activeDrive, setActiveDrive] = useState('C:')
  const [scanStatus, setScanStatus] = useState({scanning: false})
  const [summary, setSummary] = useState(null)
  const [tab, setTab] = useState('folders')
  const [folderData, setFolderData] = useState(null)
  const [selectedCat, setSelectedCat] = useState('Videos')
  const [catData, setCatData] = useState(null)
  const [forgottenMode, setForgottenMode] = useState('all')
  const [forgottenFiles, setForgottenFiles] = useState([])
  const [searchQuery, setSearchQuery] = useState('')

  const folderPathRef = useRef(null)
  folderPathRef.current = folderData?.path || null

  useEffect(() => {
    document.documentElement.setAttribute('data-theme', theme)
    localStorage.setItem('slate-theme', theme)
    nativeCall('setTheme', {theme}).catch(() => {})
  }, [theme])

  useEffect(() => {
    if (!infoOpen) return
    const onDocMouseDown = (e) => {
      if (infoWrapRef.current && !infoWrapRef.current.contains(e.target)) {
        setInfoOpen(false)
      }
    }
    const onKeyDown = (e) => {
      if (e.key === 'Escape') setInfoOpen(false)
    }
    document.addEventListener('mousedown', onDocMouseDown)
    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('mousedown', onDocMouseDown)
      document.removeEventListener('keydown', onKeyDown)
    }
  }, [infoOpen])

  const openInfoPopover = useCallback(() => {
    if (infoCloseTimerRef.current) {
      clearTimeout(infoCloseTimerRef.current)
      infoCloseTimerRef.current = null
    }
    setInfoOpen(true)
  }, [])

  const scheduleCloseInfoPopover = useCallback(() => {
    if (infoCloseTimerRef.current) clearTimeout(infoCloseTimerRef.current)
    infoCloseTimerRef.current = setTimeout(() => {
      setInfoOpen(false)
      infoCloseTimerRef.current = null
    }, 200)
  }, [])

  const notify = useCallback(
    (body, isError = false, uniqueID = undefined, autoHideDuration = undefined) => {
      showToast({
        body,
        type: isError ? 'error' : 'info',
        uniqueID,
        ...(typeof autoHideDuration === 'number' ? {autoHideDuration} : {}),
      })
    },
    [showToast],
  )

  useEffect(() => {
    nativeCall('checkForUpdates')
      .then((res) => {
        if (res) setUpdateInfo(res)
      })
      .catch(() => {})
  }, [])

  const handleCheckForUpdates = useCallback(async () => {
    setCheckingUpdate(true)
    try {
      const res = await nativeCall('checkForUpdates')
      setUpdateInfo(res)
      if (res?.updateAvailable) {
        notify(`Update v${res.latestVersion} is available`, false, 'update-avail')
      } else if (res?.error) {
        notify(`Update check failed: ${res.error}`, true, 'update-err')
      } else {
        notify(`Slate v${res?.currentVersion || '1.0.0'} is up to date`, false, 'update-ok', 2200)
      }
    } catch (e) {
      notify(e.message || 'Could not check for updates', true, 'update-err')
    } finally {
      setCheckingUpdate(false)
    }
  }, [notify])

  const handleInstallUpdate = useCallback(() => {
    if (!updateInfo?.downloadUrl) return
    alert({
      title: `Update to Slate v${updateInfo.latestVersion}?`,
      message:
        'Slate will download the latest installer from GitHub Releases, update in place, and relaunch automatically.',
      confirmLabel: installingUpdate ? 'Downloading…' : 'Update & Relaunch',
      cancelLabel: 'Later',
      onConfirm: async () => {
        setInstallingUpdate(true)
        notify(`Downloading Slate v${updateInfo.latestVersion}…`, false, 'update-dl', 15000)
        try {
          await nativeCall('installUpdate', {
            url: updateInfo.downloadUrl,
            version: updateInfo.latestVersion,
          })
        } catch (e) {
          setInstallingUpdate(false)
          notify(e.message || 'Update failed', true, 'update-err')
        }
      },
    })
  }, [alert, installingUpdate, notify, updateInfo])
  const loadDrives = useCallback(async () => {
    try {
      const data = await nativeCall('getDrives')
      setDrives(data.drives || [])
      setRecycleBin(data.recycleBin || {size: 0, items: 0})
      setIsAdmin(Boolean(data.isAdmin))
      if (data.drives?.length && !data.drives.some((d) => d.letter === activeDrive)) {
        setActiveDrive(data.drives[0].letter)
      }
    } catch (e) {
      notify(e.message || 'Could not load drives', true, 'drives-err')
    }
  }, [activeDrive, notify])

  const loadDriveViews = useCallback(
    async (drive, targetPath = null) => {
      try {
        const sumData = await nativeCall('getSummary', {drive})
        setSummary(sumData)
        if (!sumData.scanned) {
          setFolderData(null)
          setCatData(null)
          setForgottenFiles([])
          return
        }
        const fPath = targetPath || `${drive}\\`
        const [folData, cData, fData] = await Promise.all([
          nativeCall('getFolder', {drive, path: fPath}).catch(() => null),
          nativeCall('getCategory', {drive, name: selectedCat}).catch(() => null),
          nativeCall('getForgotten', {drive, mode: forgottenMode}).catch(() => null),
        ])
        if (folData) setFolderData(folData)
        if (cData) setCatData(cData)
        if (fData) setForgottenFiles(fData.files || [])
      } catch {
        // ignore transient view fetch errors
      }
    },
    [selectedCat, forgottenMode],
  )

  useEffect(() => {
    setSearchQuery('')
    let cancelled = false
    Promise.all([loadDrives(), loadDriveViews(activeDrive)]).finally(() => {
      if (cancelled || initialReadySentRef.current) return
      requestAnimationFrame(() => {
        requestAnimationFrame(() => {
          if (cancelled || initialReadySentRef.current) return
          initialReadySentRef.current = true
          nativeCall('appReady').catch(() => {})
        })
      })
    })
    return () => {
      cancelled = true
    }
  }, [activeDrive, loadDrives, loadDriveViews])

  useEffect(() => {
    if (!summary?.scanned) return
    nativeCall('getCategory', {drive: activeDrive, name: selectedCat})
      .then((d) => d && setCatData(d))
      .catch(() => {})
  }, [activeDrive, selectedCat, summary?.scanned])

  useEffect(() => {
    if (!summary?.scanned) return
    nativeCall('getForgotten', {drive: activeDrive, mode: forgottenMode})
      .then((d) => d && setForgottenFiles(d.files || []))
      .catch(() => {})
  }, [activeDrive, forgottenMode, summary?.scanned])

  useEffect(() => {
    if (!scanStatus.scanning) return
    const id = setInterval(async () => {
      try {
        const st = await nativeCall('getScanStatus')
        setScanStatus(st)
        if (!st.scanning) {
          clearInterval(id)
          await loadDrives()
          await loadDriveViews(st.drive || activeDrive)
          if (st.error) notify(st.error, true, 'scan-status')
          else notify(`Scanned ${st.drive} in ${(st.elapsedMs / 1000).toFixed(1)}s`, false, 'scan-status', 900)
        }
      } catch {
        clearInterval(id)
      }
    }, 200)
    return () => clearInterval(id)
  }, [scanStatus.scanning, activeDrive, loadDrives, loadDriveViews, notify])

  const startScan = async (drive = activeDrive) => {
    try {
      const d = await nativeCall('startScan', {drive})
      if (d.started) {
        setScanStatus({scanning: true, drive, scannedFiles: 0, scannedBytes: 0, currentPath: `${drive}\\`})
      } else if (d.status) {
        setScanStatus(d.status)
      }
    } catch (e) {
      notify(e.message || 'Scan failed to start', true, 'scan-start')
    }
  }

  const openFolder = async (folderPath) => {
    try {
      const d = await nativeCall('getFolder', {drive: activeDrive, path: folderPath})
      setFolderData(d)
      setTab('folders')
      setSearchQuery('')
    } catch (e) {
      notify(e.message || 'Could not open folder', true, 'folder-err')
    }
  }

  const revealItem = async (targetPath) => {
    try {
      await nativeCall('revealPath', {path: targetPath})
    } catch (e) {
      notify(e.message || 'Could not reveal item in Explorer', true, 'reveal-err')
    }
  }

  const confirmTrashItem = (item) => {
    const itemSize = fmtBytes(item.size)
    const targetPath = item.path
    alert.show({
      title: `Move "${item.name}" to Recycle Bin?`,
      description: `${targetPath} (${itemSize}) will be moved to the Windows Recycle Bin and can be restored from there.`,
      actionLabel: 'Move to Trash',
      actionVariant: 'destructive',
      onAction: async () => {
        try {
          const d = await nativeCall('moveToTrash', {path: targetPath})
          if (!d.ok) {
            alert.hide()
            notify(d.error || 'Could not move item to Recycle Bin', true, 'trash-err')
            return
          }

          if (d.recycleBin) setRecycleBin(d.recycleBin)
          if (d.drives) setDrives(d.drives)
          if (d.summary) setSummary(d.summary)

          // Immediately purge from visible lists without waiting or rescanning
          setFolderData((prev) =>
            prev
              ? {
                  ...prev,
                  items: (prev.items || []).filter((it) => !isSameOrChild(it.path, targetPath)),
                }
              : prev,
          )
          setCatData((prev) =>
            prev
              ? {
                  ...prev,
                  files: (prev.files || []).filter((f) => !isSameOrChild(f.path, targetPath)),
                }
              : prev,
          )
          setForgottenFiles((prev) => prev.filter((f) => !isSameOrChild(f.path, targetPath)))

          alert.hide()
          notify(`Moved "${item.name}" to Recycle Bin`, false, 'trash-ok')

          // Sync exact updated folder/category/forgotten details from backend cache
          const currentFolder = folderPathRef.current || `${activeDrive}\\`
          await loadDriveViews(activeDrive, currentFolder)
        } catch (e) {
          alert.hide()
          notify(e.message || 'Could not move item to Recycle Bin', true, 'trash-err')
        }
      },
    })
  }

  const confirmEmptyTrash = () => {
    alert.show({
      title: 'Empty Recycle Bin?',
      description: `Permanently delete ${recycleBin.items.toLocaleString()} items (${fmtBytes(recycleBin.size)}) from the Windows Recycle Bin. This cannot be undone.`,
      actionLabel: 'Empty Trash',
      actionVariant: 'destructive',
      onAction: async () => {
        try {
          const d = await nativeCall('emptyTrash')
          if (d.recycleBin) setRecycleBin(d.recycleBin)
          if (d.drives) setDrives(d.drives)
          alert.hide()
          if (d.ok) {
            notify('Recycle Bin emptied', false, 'empty-trash')
          } else {
            notify(d.error || 'Could not empty Recycle Bin', true, 'empty-trash')
          }
        } catch (e) {
          alert.hide()
          notify(e.message || 'Could not empty Recycle Bin', true, 'empty-trash')
        }
      },
    })
  }

  const currentDrive = useMemo(
    () => drives.find((d) => d.letter === activeDrive) || drives[0],
    [drives, activeDrive],
  )

  const q = searchQuery.trim().toLowerCase()

  const filteredFolderItems = useMemo(() => {
    const raw = folderData?.items || []
    if (!q) return raw
    return raw.filter(
      (it) =>
        it.name.toLowerCase().includes(q) ||
        it.path.toLowerCase().includes(q),
    )
  }, [folderData, q])

  const filteredCatFiles = useMemo(() => {
    const raw = catData?.files || []
    if (!q) return raw
    return raw.filter(
      (f) =>
        f.name.toLowerCase().includes(q) ||
        f.path.toLowerCase().includes(q),
    )
  }, [catData, q])

  const filteredForgottenFiles = useMemo(() => {
    if (!q) return forgottenFiles
    return forgottenFiles.filter(
      (f) =>
        f.name.toLowerCase().includes(q) ||
        f.path.toLowerCase().includes(q) ||
        (f.category || '').toLowerCase().includes(q),
    )
  }, [forgottenFiles, q])

  // Table sorting via Astryx useTableSortableState + useTableSortable
  const folderSort = useTableSortableState({
    data: filteredFolderItems,
    defaultSort: [{sortKey: 'size', direction: 'descending'}],
  })
  const folderSortPlugin = useTableSortable(folderSort.sortConfig)

  const catSort = useTableSortableState({
    data: filteredCatFiles,
    defaultSort: [{sortKey: 'size', direction: 'descending'}],
  })
  const catSortPlugin = useTableSortable(catSort.sortConfig)

  const forgSort = useTableSortableState({
    data: filteredForgottenFiles,
    defaultSort: [{sortKey: 'size', direction: 'descending'}],
  })
  const forgSortPlugin = useTableSortable(forgSort.sortConfig)

  const renderRowActions = useCallback(
    (item) => (
      <HStack gap={1} hAlign="end">
        <IconButton
          variant="ghost"
          size="sm"
          label={`Reveal ${item.name} in Explorer`}
          tooltip="Reveal in Explorer"
          icon={<Icon icon={FolderOpen} />}
          onClick={() => revealItem(item.path)}
        />
        <IconButton
          variant="ghost"
          size="sm"
          label={`Move ${item.name} to Recycle Bin`}
          tooltip="Move to Recycle Bin"
          icon={<Icon icon={Trash2} />}
          onClick={() => confirmTrashItem(item)}
        />
      </HStack>
    ),
    [confirmTrashItem],
  )

  const folderColumns = useMemo(
    () => [
      {
        key: 'name',
        header: 'Name',
        width: proportional(3, {minWidth: 220}),
        sortable: true,
        renderCell: (item) =>
          item.type === 'folder' ? (
            <Button
              variant="ghost"
              size="sm"
              label={item.name}
              icon={<Icon icon={Folder} />}
              onClick={() => openFolder(item.path)}
            />
          ) : (
            <HStack gap={2} vAlign="center">
              <Icon icon={File} size="sm" color="secondary" />
              <Text maxLines={1}>{item.name}</Text>
            </HStack>
          ),
      },
      {
        key: 'size',
        header: 'Size',
        width: pixel(120),
        align: 'end',
        sortable: true,
        renderCell: (item) => (
          <Text hasTabularNumbers weight="medium">
            {fmtBytes(item.size)}
          </Text>
        ),
      },
      {
        key: 'pct',
        header: 'Share',
        width: pixel(130),
        sortable: true,
        renderCell: (item) => (
          <HStack gap={2} vAlign="center">
            <StackItem size="fill">
              <ProgressBar
                label={`${item.name} share`}
                isLabelHidden
                value={Math.min(100, item.pct || 0)}
                max={100}
                variant="neutral"
              />
            </StackItem>
            <Text type="supporting" color="secondary" hasTabularNumbers>
              {item.pct}%
            </Text>
          </HStack>
        ),
      },
      {
        key: 'mtime',
        header: 'Modified',
        width: pixel(120),
        sortable: true,
        renderCell: (item) => (
          <Text type="supporting" color="secondary" hasTabularNumbers>
            {fmtDate(item.mtime)}
          </Text>
        ),
      },
      {
        key: 'actions',
        header: 'Actions',
        width: pixel(92),
        align: 'end',
        renderCell: renderRowActions,
      },
    ],
    [renderRowActions],
  )

  const categoryColumns = useMemo(
    () => [
      {
        key: 'name',
        header: `${catData?.name || selectedCat} — Largest Files`,
        width: proportional(3, {minWidth: 260}),
        sortable: true,
        renderCell: (f) => (
          <VStack gap={0}>
            <Text weight="medium" maxLines={1}>
              {f.name}
            </Text>
            <Text type="supporting" color="secondary" maxLines={1}>
              {f.path}
            </Text>
          </VStack>
        ),
      },
      {
        key: 'size',
        header: 'Size',
        width: pixel(110),
        align: 'end',
        sortable: true,
        renderCell: (f) => (
          <Text hasTabularNumbers weight="medium">
            {fmtBytes(f.size)}
          </Text>
        ),
      },
      {
        key: 'mtime',
        header: 'Modified',
        width: pixel(160),
        sortable: true,
        renderCell: (f) => (
          <Text type="supporting" color="secondary" hasTabularNumbers>
            {fmtDate(f.mtime)} · {fmtAge(f.ageDays)}
          </Text>
        ),
      },
      {
        key: 'actions',
        header: 'Actions',
        width: pixel(92),
        align: 'end',
        renderCell: renderRowActions,
      },
    ],
    [catData?.name, selectedCat, renderRowActions],
  )

  const forgottenColumns = useMemo(
    () => [
      {
        key: 'name',
        header: 'File',
        width: proportional(3, {minWidth: 240}),
        sortable: true,
        renderCell: (f) => (
          <VStack gap={0}>
            <Text weight="medium" maxLines={1}>
              {f.name}
            </Text>
            <Text type="supporting" color="secondary" maxLines={1}>
              {f.path}
            </Text>
          </VStack>
        ),
      },
      {
        key: 'category',
        header: 'Category',
        width: pixel(135),
        sortable: true,
        renderCell: (f) => (
          <Text type="supporting" color="secondary">
            {f.category}
          </Text>
        ),
      },
      {
        key: 'size',
        header: 'Size',
        width: pixel(110),
        align: 'end',
        sortable: true,
        renderCell: (f) => (
          <Text hasTabularNumbers weight="medium">
            {fmtBytes(f.size)}
          </Text>
        ),
      },
      {
        key: 'ageDays',
        header: 'Untouched',
        width: pixel(165),
        sortable: true,
        renderCell: (f) => (
          <Text type="supporting" color="secondary" hasTabularNumbers>
            {fmtAge(f.ageDays)} · {fmtDate(f.mtime)}
          </Text>
        ),
      },
      {
        key: 'actions',
        header: 'Actions',
        width: pixel(92),
        align: 'end',
        renderCell: renderRowActions,
      },
    ],
    [renderRowActions],
  )

  const emptySearchState = q ? (
    <EmptyState
      isCompact
      icon={<Icon icon={Search} />}
      title="No matching items"
      description={`Nothing matched "${searchQuery}".`}
      actions={
        <Button
          label="Clear filter"
          variant="secondary"
          size="sm"
          onClick={() => setSearchQuery('')}
        />
      }
    />
  ) : undefined

  const handleHeaderMouseDown = (e) => {
    if (e.button !== 0) return
    if (e.target.closest('button, a, input, [role="radio"], [role="radiogroup"]')) return
    nativeCall('winDrag').catch(() => {})
  }

  const handleHeaderDoubleClick = (e) => {
    if (e.target.closest('button, a, input, [role="radio"], [role="radiogroup"]')) return
    nativeCall('winToggleMaximize')
      .then((res) => {
        if (typeof res?.maximized === 'boolean') setIsMaximized(res.maximized)
      })
      .catch(() => {})
  }

  return (
    <div style={{display: 'flex', flexDirection: 'column', minHeight: '100vh'}}>
      <div
        onMouseDown={handleHeaderMouseDown}
        onDoubleClick={handleHeaderDoubleClick}
        style={{
          height: 38,
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'flex-end',
          padding: 0,
          background: theme === 'dark' ? '#000000' : '#f5f5f7',
          borderBottom: theme === 'dark' ? '1px solid rgba(255,255,255,0.08)' : '1px solid rgba(0,0,0,0.06)',
          userSelect: 'none',
          WebkitUserSelect: 'none',
          flexShrink: 0,
        }}
      >
        <div style={{display: 'flex', alignItems: 'stretch', height: '100%', gap: 2}}>
          {[
            {
              key: 'min',
              label: 'Minimize',
              onClick: () => nativeCall('winMinimize').catch(() => {}),
              icon: <Minus size={15} strokeWidth={1.75} />,
              isClose: false,
            },
            {
              key: 'max',
              label: isMaximized ? 'Restore' : 'Maximize',
              onClick: () =>
                nativeCall('winToggleMaximize')
                  .then((res) => {
                    if (typeof res?.maximized === 'boolean') setIsMaximized(res.maximized)
                  })
                  .catch(() => {}),
              icon: isMaximized ? <Copy size={13} strokeWidth={1.75} /> : <Square size={13} strokeWidth={1.75} />,
              isClose: false,
            },
            {
              key: 'close',
              label: 'Close',
              onClick: () => nativeCall('winClose').catch(() => {}),
              icon: <X size={16} strokeWidth={1.75} />,
              isClose: true,
            },
          ].map((btn) => {
            const hovered = hoveredWinBtn === btn.key
            const bg = hovered
              ? btn.isClose
                ? '#e81123'
                : theme === 'dark'
                  ? 'rgba(255,255,255,0.10)'
                  : 'rgba(0,0,0,0.07)'
              : 'transparent'
            const fg = hovered && btn.isClose ? '#ffffff' : theme === 'dark' ? '#f5f5f7' : '#1d1d1f'
            return (
              <button
                key={btn.key}
                type="button"
                aria-label={btn.label}
                title={btn.label}
                onClick={btn.onClick}
                onMouseEnter={() => setHoveredWinBtn(btn.key)}
                onMouseLeave={() => setHoveredWinBtn(null)}
                style={{
                  width: 46,
                  height: '100%',
                  display: 'flex',
                  alignItems: 'center',
                  justifyContent: 'center',
                  border: 'none',
                  outline: 'none',
                  background: bg,
                  color: fg,
                  cursor: 'default',
                  transition: 'background 120ms ease, color 120ms ease',
                }}
              >
                {btn.icon}
              </button>
            )
          })}
        </div>
      </div>
      <Layout contentWidth={1480} padding={0}>
        <LayoutHeader hasDivider padding={0} style={{paddingLeft: 12, paddingRight: 12}}>
          <TopNav
            label="Slate navigation"
          heading={
            <HStack gap={2} vAlign="center">
              <img src="/icon.png" alt="Slate" width={22} height={22} />
              <Heading level={4}>Slate</Heading>
              {isAdmin && (
                <StatusDot
                  variant="accent"
                  label="Administrator"
                  tooltip="Running elevated with full drive access"
                />
              )}
            </HStack>
          }
          startContent={
            drives.length > 0 ? (
              <SegmentedControl
                label="Select drive"
                size="sm"
                value={activeDrive}
                onChange={setActiveDrive}
              >
                {drives.map((d) => (
                  <SegmentedControlItem
                    key={d.letter}
                    value={d.letter}
                    label={`${d.letter} ${fmtBytes(d.used)} / ${fmtBytes(d.total)}`}
                  />
                ))}
              </SegmentedControl>
            ) : null
          }
          endContent={
            <HStack gap={2} vAlign="center">
              {updateInfo?.updateAvailable && (
                <Button
                  variant="secondary"
                  size="sm"
                  icon={<Icon icon={Download} />}
                  isLoading={installingUpdate}
                  label={`Update v${updateInfo.latestVersion}`}
                  onClick={handleInstallUpdate}
                />
              )}
              <Button
                variant="secondary"
                size="sm"
                icon={<Icon icon={Trash2} />}
                label={
                  recycleBin.items > 0 || recycleBin.size > 0
                    ? `Empty Trash (${fmtBytes(recycleBin.size)})`
                    : 'Trash Empty'
                }
                isDisabled={recycleBin.items === 0 && recycleBin.size === 0}
                onClick={confirmEmptyTrash}
              />
              <Button
                variant="primary"
                size="sm"
                icon={<Icon icon={RefreshCw} />}
                isLoading={scanStatus.scanning}
                label={
                  scanStatus.scanning
                    ? `Scanning ${scanStatus.drive}…`
                    : summary?.scanned
                      ? `Rescan ${activeDrive}`
                      : `Scan ${activeDrive}`
                }
                onClick={() => startScan(activeDrive)}
              />
              <IconButton
                variant="ghost"
                size="sm"
                label={theme === 'light' ? 'Switch to dark theme' : 'Switch to light theme'}
                tooltip={theme === 'light' ? 'Dark mode' : 'Light mode'}
                icon={<Icon icon={theme === 'light' ? Moon : Sun} />}
                onClick={() => setTheme((t) => (t === 'light' ? 'dark' : 'light'))}
              />
              <div
                ref={infoWrapRef}
                onMouseEnter={openInfoPopover}
                onMouseLeave={scheduleCloseInfoPopover}
                style={{position: 'relative', display: 'inline-flex', alignItems: 'center'}}
              >
                <IconButton
                  variant="ghost"
                  size="sm"
                  label="About Slate"
                  icon={<Icon icon={Info} />}
                  onClick={() => setInfoOpen((v) => !v)}
                />
                {infoOpen && (
                  <div
                    role="dialog"
                    aria-label="About Slate"
                    onMouseEnter={openInfoPopover}
                    onMouseLeave={scheduleCloseInfoPopover}
                    style={{
                      position: 'absolute',
                      top: 'calc(100% + 8px)',
                      right: 0,
                      zIndex: 1000,
                      whiteSpace: 'nowrap',
                      padding: '8px 12px',
                      borderRadius: 10,
                      fontSize: 13,
                      lineHeight: 1.4,
                      background: theme === 'dark' ? '#141416' : '#ffffff',
                      color: theme === 'dark' ? '#f5f5f7' : '#1d1d1f',
                      border: theme === 'dark' ? '1px solid rgba(255,255,255,0.14)' : '1px solid rgba(0,0,0,0.12)',
                      boxShadow: theme === 'dark' ? '0 8px 24px rgba(0,0,0,0.45)' : '0 8px 24px rgba(0,0,0,0.12)',
                    }}
                  >
                    <div style={{fontWeight: 600, marginBottom: 4}}>
                      Slate v{updateInfo?.currentVersion || '1.0.0'}
                    </div>
                    <div style={{marginBottom: 8}}>
                      made by{' '}
                      <a
                        href="https://whsiamhasan.nichesite.org/"
                        onMouseEnter={() => setInfoLinkHovered(true)}
                        onMouseLeave={() => setInfoLinkHovered(false)}
                        onClick={(e) => {
                          e.preventDefault()
                          nativeCall('openUrl', {url: 'https://whsiamhasan.nichesite.org/'}).catch(() => {
                            window.open('https://whsiamhasan.nichesite.org/', '_blank', 'noopener,noreferrer')
                          })
                          setInfoOpen(false)
                        }}
                        style={{
                          color: theme === 'dark' ? '#ffffff' : '#000000',
                          fontWeight: 600,
                          textDecoration: infoLinkHovered ? 'underline' : 'none',
                          cursor: 'pointer',
                        }}
                      >
                        whsiamhasan
                      </a>
                    </div>
                    <Button
                      variant={updateInfo?.updateAvailable ? 'primary' : 'secondary'}
                      size="sm"
                      icon={<Icon icon={updateInfo?.updateAvailable ? Download : RefreshCw} />}
                      isLoading={checkingUpdate || installingUpdate}
                      label={
                        updateInfo?.updateAvailable
                          ? `Install v${updateInfo.latestVersion}`
                          : 'Check for Updates'
                      }
                      onClick={() => {
                        setInfoOpen(false)
                        if (updateInfo?.updateAvailable) handleInstallUpdate()
                        else handleCheckForUpdates()
                      }}
                    />
                  </div>
                )}
              </div>
            </HStack>
          }
          />
      </LayoutHeader>

      <LayoutContent padding={5}>
        <VStack gap={4}>
          {scanStatus.scanning && (
            <Card padding={4}>
              <VStack gap={2}>
                <HStack hAlign="between" vAlign="center" gap={3}>
                  <Text weight="semibold" hasTabularNumbers>
                    Scanning {scanStatus.drive} · {(scanStatus.scannedFiles || 0).toLocaleString()} files ·{' '}
                    {fmtBytes(scanStatus.scannedBytes)}
                  </Text>
                  <Text type="supporting" color="secondary" maxLines={1}>
                    {scanStatus.currentPath}
                  </Text>
                </HStack>
                <ProgressBar label={`Scanning ${scanStatus.drive}`} isLabelHidden isIndeterminate />
              </VStack>
            </Card>
          )}

          {currentDrive && (
            <Card padding={5}>
              <VStack gap={4}>
                <HStack hAlign="between" vAlign="center" wrap="wrap" gap={3}>
                  <HStack gap={2} vAlign="center">
                    <Icon icon={HardDrive} size="md" color="secondary" />
                    <Heading level={2}>
                      {currentDrive.label} ({currentDrive.letter})
                    </Heading>
                  </HStack>
                  <HStack gap={4} wrap="wrap" vAlign="center">
                    <Text hasTabularNumbers>
                      <strong>{fmtBytes(currentDrive.used)}</strong> used
                    </Text>
                    <Text color="secondary" hasTabularNumbers>
                      {fmtBytes(currentDrive.free)} free
                    </Text>
                    <Text color="secondary" hasTabularNumbers>
                      {fmtBytes(currentDrive.total)} total ({currentDrive.usedPct}%)
                    </Text>
                    {summary?.scanned && (
                      <Text type="supporting" color="secondary" hasTabularNumbers>
                        {summary.totalFiles.toLocaleString()} files · {(summary.elapsedMs / 1000).toFixed(1)}s
                      </Text>
                    )}
                  </HStack>
                </HStack>

                <ProgressBar
                  label={`${currentDrive.letter} disk usage`}
                  isLabelHidden
                  value={currentDrive.usedPct}
                  max={100}
                  variant="neutral"
                />

                {summary?.scanned && (
                  <Grid columns={{minWidth: 132, repeat: 'fit'}} gap={2}>
                    {summary.categories.map((c) => (
                      <SelectableCard
                        key={c.name}
                        padding={3}
                        label={`${c.name} ${fmtBytes(c.size)}`}
                        isSelected={tab === 'categories' && selectedCat === c.name}
                        onChange={() => {
                          setSelectedCat(c.name)
                          setTab('categories')
                        }}
                      >
                        <VStack gap={1}>
                          <Text type="supporting" color="secondary" maxLines={1}>
                            {c.name}
                          </Text>
                          <Text type="large" weight="semibold" hasTabularNumbers>
                            {fmtBytes(c.size)}
                          </Text>
                          <Text type="supporting" color="secondary" hasTabularNumbers>
                            {c.count.toLocaleString()} files
                          </Text>
                        </VStack>
                      </SelectableCard>
                    ))}
                  </Grid>
                )}
              </VStack>
            </Card>
          )}

          {!summary?.scanned ? (
            <Card padding={6}>
              <EmptyState
                icon={<Icon icon={HardDrive} />}
                title={`${activeDrive} has not been scanned yet`}
                description="Run a fast local scan to inspect top folders, file categories, and forgotten large files."
                actions={
                  <Button
                    variant="primary"
                    label={scanStatus.scanning ? 'Scanning…' : `Scan ${activeDrive}`}
                    isLoading={scanStatus.scanning}
                    onClick={() => startScan(activeDrive)}
                  />
                }
              />
            </Card>
          ) : (
            <VStack gap={3}>
              <HStack hAlign="between" vAlign="center" wrap="wrap" gap={3}>
                <SegmentedControl label="Analysis view" value={tab} onChange={setTab}>
                  <SegmentedControlItem value="folders" label="Folders" />
                  <SegmentedControlItem value="categories" label="Categories" />
                  <SegmentedControlItem
                    value="forgotten"
                    label={`Forgotten & Huge (${summary.forgottenCount})`}
                  />
                </SegmentedControl>

                <StackItem size="static">
                  <TextInput
                    type="search"
                    label="Filter current view"
                    isLabelHidden
                    placeholder="Filter by name or path…"
                    value={searchQuery}
                    onChange={setSearchQuery}
                    size="sm"
                    isClearable
                    width={260}
                  />
                </StackItem>
              </HStack>

              {tab === 'folders' && folderData?.breadcrumbs && (
                <HStack hAlign="between" vAlign="center" wrap="wrap" gap={2}>
                  <Breadcrumbs label="Folder path" variant="supporting">
                    {folderData.breadcrumbs.map((b, idx) => {
                      const isLast = idx === folderData.breadcrumbs.length - 1
                      return (
                        <BreadcrumbItem
                          key={b.path}
                          isCurrent={isLast}
                          onClick={isLast ? undefined : () => openFolder(b.path)}
                        >
                          {b.name}
                        </BreadcrumbItem>
                      )
                    })}
                  </Breadcrumbs>
                  <Text type="supporting" color="secondary" hasTabularNumbers>
                    {fmtBytes(folderData.size)} · {(folderData.files || 0).toLocaleString()} files
                  </Text>
                </HStack>
              )}

              {tab === 'forgotten' && (
                <HStack hAlign="between" vAlign="center" wrap="wrap" gap={2}>
                  <SegmentedControl
                    label="Forgotten file filter"
                    size="sm"
                    value={forgottenMode}
                    onChange={setForgottenMode}
                  >
                    <SegmentedControlItem value="all" label="All" />
                    <SegmentedControlItem value="huge" label="> 500 MB" />
                    <SegmentedControlItem value="old" label="6+ Months" />
                    <SegmentedControlItem value="both" label="Huge & Old" />
                  </SegmentedControl>
                  <Text type="supporting" color="secondary" hasTabularNumbers>
                    {filteredForgottenFiles.length} items shown
                  </Text>
                </HStack>
              )}

              <Divider />

              {tab === 'folders' && (
                <Table
                  data={folderSort.sortedData}
                  columns={folderColumns}
                  idKey="path"
                  density="compact"
                  hasHover
                  textOverflow="truncate"
                  plugins={{sort: folderSortPlugin}}
                  emptyState={
                    emptySearchState || (
                      <EmptyState isCompact title="Empty folder" description="This folder contains no items." />
                    )
                  }
                />
              )}

              {tab === 'categories' && (
                <Table
                  data={catSort.sortedData}
                  columns={categoryColumns}
                  idKey="path"
                  density="compact"
                  hasHover
                  textOverflow="truncate"
                  plugins={{sort: catSortPlugin}}
                  emptyState={
                    emptySearchState || (
                      <EmptyState
                        isCompact
                        title="No files in this category"
                        description={`No files categorized under ${selectedCat} on ${activeDrive}.`}
                      />
                    )
                  }
                />
              )}

              {tab === 'forgotten' && (
                <Table
                  data={forgSort.sortedData}
                  columns={forgottenColumns}
                  idKey="path"
                  density="compact"
                  hasHover
                  textOverflow="truncate"
                  plugins={{sort: forgSortPlugin}}
                  emptyState={
                    emptySearchState || (
                      <EmptyState
                        isCompact
                        title="No forgotten or huge files"
                        description="No files match the selected size or age threshold."
                      />
                    )
                  }
                />
              )}
            </VStack>
          )}
        </VStack>
      </LayoutContent>

      {alert.element}
    </Layout>
    </div>
  )
}

export default function App() {
  const [theme] = useState(() => localStorage.getItem('slate-theme') || 'dark')
  // Theme mode inside SlateWorkspace controls the root Theme; keep Theme wrapper around SlateWorkspace
  return <ThemedRoot initialTheme={theme} />
}

function ThemedRoot({initialTheme}) {
  const [mode, setMode] = useState(initialTheme)

  useEffect(() => {
    const obs = new MutationObserver(() => {
      const attr = document.documentElement.getAttribute('data-theme')
      if (attr === 'light' || attr === 'dark') setMode(attr)
    })
    obs.observe(document.documentElement, {attributes: true, attributeFilter: ['data-theme']})
    return () => obs.disconnect()
  }, [])

  return (
    <Theme theme={slateTheme} mode={mode}>
      <ToastViewport position="bottom-end">
        <SlateWorkspace />
      </ToastViewport>
    </Theme>
  )
}
