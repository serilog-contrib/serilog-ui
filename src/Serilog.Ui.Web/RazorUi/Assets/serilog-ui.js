// Entry module of the serilog-ui Razor UI. The server passes its settings as data attributes on <body>.
// The page URL is the only state: a change writes the URL, then loads the logs for it.
const { basePath, authType, blocked } = document.body.dataset

export const settings = Object.freeze({
  basePath,
  authType,
  blocked: blocked === 'true',
})

const typingDelay = 700
// choices in one radio group that follow each other faster are steps to the one that is meant
const choiceDelay = 1000

const summary = document.getElementById('summary')
const filters = document.getElementById('filters')
const logs = document.getElementById('logs')
const accessDenied = document.getElementById('access-denied')
const notifications = document.getElementById('notifications')
const details = document.getElementById('details')
const detailsTitle = document.getElementById('details-title')
const detailsContent = document.getElementById('details-content')
const copyStatus = document.getElementById('copy-status')
const live = document.querySelector('.live')
const liveState = document.getElementById('live-state')
const liveSelect = document.getElementById('live-refresh')
const timeZoneButton = document.querySelector('[data-action="time-zone"]')
// only on pages with Basic or Jwt authentication
const login = document.getElementById('login')
const authorizeButton = document.querySelector('[data-action="authorize"]')

const themeKey = 'serilog_ui_theme'
const jwtKey = 'serilog_ui_jwt_bearerToken'
const userKey = 'serilog_ui_basic_user'

// what the session remembers. Without storage, when the browser blocks the data of the site, a login lasts for this page
function inSession(action) {
  try {
    return action(sessionStorage)
  } catch {
    return null
  }
}

// the Authorization header; null while nobody has logged in here. It is the only place that knows the Basic password
let authorization = null
// while locked, the page shows no logs and sends no fragment request
let locked = settings.blocked

function authorizedFetch(url, options = {}) {
  const headers = new Headers(options.headers)
  if (authorization) headers.set('Authorization', authorization)

  return fetch(url, { ...options, headers })
}

// the one place that sends fragment requests
async function fetchFragment(name, query, signal) {
  const response = await authorizedFetch(`${basePath}/ui/${name}${query}`, { signal })
  // the server encodes its fragments, and a template runs nothing
  const template = document.createElement('template')
  template.innerHTML = await response.text()

  return { status: response.status, content: template.content }
}

function errorPanel(title) {
  const panel = document.createElement('section')
  panel.className = 'error-panel'
  panel.setAttribute('role', 'alert')
  const heading = document.createElement('h2')
  heading.textContent = title
  panel.append(heading)

  return panel
}

// what to show for a fragment: only our own root or error panel is inserted, nothing when access is denied
async function loadFragment(name, query, root, what, signal) {
  try {
    const { status, content } = await fetchFragment(name, query, signal)
    if (status === 403) return { nodes: [], denied: true }

    const first = content.firstElementChild
    if (first?.matches(root)) return { nodes: [content], ok: status < 300 }
    if (first?.matches('section.error-panel')) return { nodes: [content] }

    return { nodes: [errorPanel(`${what} could not be loaded (HTTP ${status})`)] }
  } catch {
    return { nodes: [errorPanel(`${what} could not be loaded`)] }
  }
}

// the fragments that answered 403 and have not loaded since
const deniedFragments = new Set()

function showAccess(name, { denied, ok }) {
  if (denied) deniedFragments.add(name)
  else if (ok) deniedFragments.delete(name)

  updateAccessDenied()
  if (denied) onForbidden()
}

function updateAccessDenied() {
  accessDenied.hidden = !locked && deniedFragments.size === 0
}

// a 403 ends the login, if the page has one: nothing is requested until the user logs in again
function onForbidden() {
  stopLive()
  if (!login) return

  const rejected = authorization !== null
  lock()
  showLogin(rejected ? forbiddenMessage : '')
}

const pad = (number, length = 2) => String(number).padStart(length, '0')
const datePart = (date) => `${pad(date.getFullYear(), 4)}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`
const timePart = (date) => `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`

// whether times are shown in UTC; otherwise in the time zone of the browser
let utc = false

// date, time and milliseconds in the chosen time zone
function timeParts(date) {
  if (!utc) return [datePart(date), timePart(date), pad(date.getMilliseconds(), 3)]

  return date.toISOString().slice(0, -1).split(/[T.]/)
}

const isToday = (date) => timeParts(date)[0] === timeParts(new Date())[0]

// by the data-format of a <time> element; the same in every locale
const timeFormats = {
  full: ([day, time]) => `${day} ${time}`,
  precise: ([day, time, milliseconds]) => `${day} ${time}.${milliseconds}`,
  // today needs no date
  short: ([day, time], today) => (today ? time : `${day} ${time}`),
}

function formatTimes(root) {
  root.querySelector('.log-table')?.classList.remove('with-dates')

  for (const element of root.querySelectorAll('time[data-format]')) {
    const date = new Date(element.dateTime)
    if (Number.isNaN(date.getTime())) continue

    const { format } = element.dataset
    const today = isToday(date)
    element.textContent = timeFormats[format](timeParts(date), today) + (utc ? ' UTC' : '')
    // the column is as wide as its times need
    if (format === 'short' && !today) element.closest('table').classList.add('with-dates')
  }
}

function toggleTimeZone() {
  utc = !utc
  timeZoneButton.textContent = `Time: ${utc ? 'UTC' : 'local'}`
  logs.classList.toggle('utc', utc)
  formatTimes(logs)
  formatTimes(details)
  showActiveFilters()
}

// date fields hold browser-local time, the URL holds UTC
function toInputValue(iso) {
  const date = new Date(iso || NaN)

  return Number.isNaN(date.getTime()) ? '' : `${datePart(date)}T${timePart(date)}`
}

const toUrlValue = (input) => (input ? new Date(input).toISOString() : '')

// equal for two queries that ask for the same, however they are written
function comparable(query) {
  const params = new URLSearchParams(query)
  for (const name of ['startDate', 'endDate']) {
    const date = new Date(params.get(name) ?? NaN)
    if (!Number.isNaN(date.getTime())) params.set(name, date.toISOString())
  }
  params.sort()

  return params.toString()
}

const filterForm = () => filters.querySelector('#filter-form')

// the filter fields the user has edited and that are not in the URL yet: the others keep what the URL says
const editedFields = new Set()

const dateNames = ['startDate', 'endDate']
// "Custom" is chosen: the date fields are shown, also while they are still empty
let customRange = false

// what a field shows for the query of the URL
function shownValue(name, params) {
  if (dateNames.includes(name)) return toInputValue(params.get(name))
  if (name === 'sort') return `${params.get('sortOn') ?? 'Timestamp'}:${params.get('sortBy') ?? 'Desc'}`
  if (name === 'range' && customRange) return 'custom'

  return params.get(name) ?? ''
}

// writes the URL to the fields that are not being edited
function fillForm() {
  const form = filterForm()
  if (!form) return

  const params = new URLSearchParams(location.search)
  if (dateNames.some((name) => toInputValue(params.get(name)))) customRange = true

  for (const field of form.querySelectorAll('[name]')) {
    if (editedFields.has(field)) continue

    const shown = shownValue(field.name, params)
    if (field.type === 'radio') {
      // the first one has no value and is the default: it stays checked when no other one matches
      if (!field.value || field.value === shown) field.checked = true
      continue
    }

    // writing the same value again would reset what a date field is in the middle of
    if (field.value !== shown) field.value = shown
    // a value that is no option leaves a select empty
    if (field.selectedIndex < 0) field.selectedIndex = 0
  }

  // some tables can only be sorted by time
  const fixedSort = logs.querySelector('[data-fixed-sort]') !== null
  for (const option of form.elements.sort.options) option.disabled = fixedSort && !option.value.startsWith('Timestamp:')

  showActiveFilters()
}

// what the URL filters by, which is not always what the fields say
function showActiveFilters() {
  const form = filterForm()
  if (!form) return

  const params = new URLSearchParams(location.search)
  const hasRange = ['range', ...dateNames].some((name) => params.has(name))
  const active = [params.has('level'), hasRange, form.elements.table.selectedIndex > 0].filter(Boolean).length
  form.querySelector('[data-action="filters"]').textContent = active ? `Filters · ${active}` : 'Filters'

  // "Custom" changes nothing before there is a date
  const range = params.get('range')
  const option = customRange && range && [...form.elements.range].find((field) => field.value === range)
  const hints = []
  if (option) hints.push(`Still showing “${option.labels[0].textContent}”. Enter a date to change that.`)
  if (utc) hints.push('Enter these dates in local time, not UTC.')
  form.querySelector('#dates-hint').textContent = hints.join(' ')
}

// a range that ends now replaces the dates, sent or not
function applyRange(params, range) {
  customRange = range === 'custom'
  // nothing to search for before there is a date
  if (customRange) return

  for (const name of dateNames) {
    const field = filterForm().elements[name]
    field.value = ''
    editedFields.delete(field)
    params.delete(name)
  }

  if (range) params.set('range', range)
  else params.delete('range')
}

// moves the edited fields to the query and says whether that changes the search; an invalid field stays edited
function applyEdits(params) {
  const before = comparable(params)

  for (const field of editedFields) {
    if (!field.validity.valid) continue
    editedFields.delete(field)

    if (field.name === 'range') {
      applyRange(params, field.value)
      continue
    }

    const isDate = dateNames.includes(field.name)
    const value = isDate ? toUrlValue(field.value) : field.value
    if (value) params.set(field.name, value)
    else params.delete(field.name)
    // dates replace a range that ends now
    if (isDate && value) params.delete('range')
  }

  return comparable(params) !== before
}

function setPage(params, page) {
  if (page > 1) params.set('page', page)
  else params.delete('page')
}

function writeUrl(method, query) {
  // the same search written differently is no new history entry
  if (method === 'pushState' && comparable(query) === comparable(location.search)) return

  history[method](null, '', `${basePath}/${query}`)
}

// what is typed in #go-to-page and not asked for yet
let typedPage = null
// removing a focused field makes the browser report a change that the user did not make
let replacingLogs = false

function replaceLogs(nodes, { keepScroll = false } = {}) {
  closeDetails()
  const restoreFocus = keepFocus(keepScroll)
  const scrollTop = keepScroll ? logs.querySelector('.rows')?.scrollTop : 0
  const { selectionStart, selectionEnd } = logs.querySelector('#go-to-page') ?? {}

  replacingLogs = true
  logs.replaceChildren(...nodes)
  replacingLogs = false

  // the same text again is not announced again
  const newSummary = logs.querySelector('[data-summary]')
  if (newSummary?.textContent === summary.textContent) newSummary.remove()
  else summary.replaceChildren(...(newSummary ? [newSummary] : []))
  formatTimes(logs)
  if (scrollTop) logs.querySelector('.rows')?.scrollTo(0, scrollTop)
  restoreFocus()

  const input = logs.querySelector('#go-to-page')
  if (!input) typedPage = null
  else if (typedPage !== null) {
    input.value = typedPage
    input.setSelectionRange(selectionStart, selectionEnd)
  }
}

// logs have no id: their time and message tell them apart
const logKey = (row) => JSON.stringify([row.querySelector('.time time').dateTime, row.querySelector('.message').textContent])
const logsLike = (key) => [...logs.querySelectorAll('tr[data-row]')].filter((row) => logKey(row) === key)

// returns how to find the row of the same log again, once the logs are replaced
function rememberLog(row) {
  const key = logKey(row)
  const position = logsLike(key).indexOf(row)

  return () => logsLike(key)[position]
}

// Returns how to focus again what is focused in the logs, once they are replaced.
// After a live refresh that is a button of the same log, or the list if the log is gone.
function keepFocus(isLive) {
  const element = document.activeElement
  if (!logs.contains(element)) return () => {}

  const { id, textContent, dataset } = element
  const row = element.closest('tr[data-row]')
  const findLog = row && rememberLog(row)

  return () => {
    let next
    // a page link keeps its text, "Next" stays "Next"; if it is gone, the current page is the closest
    if (dataset.page) {
      const links = [...logs.querySelectorAll('a[data-page]')]
      next = links.find((link) => link.textContent === textContent) ?? logs.querySelector('a[aria-current]')
    } else if (dataset.level && !isLive) {
      // the user has asked for this level: the list starts at its top again
      next = logs.querySelector(`button[data-level="${dataset.level}"]`)
    } else if (row) {
      next = findLog()?.querySelector(dataset.level ? 'button[data-level]' : '.open-details') ?? logs.querySelector('.rows')
    } else if (id) next = logs.querySelector(`#${id}`)
    else if (element.matches('.rows')) next = logs.querySelector('.rows')

    next?.focus({ preventScroll: true })
  }
}

let latestRequest = 0
let controller
// the request for the logs that is on its way: 'live' for a live refresh, 'user' for every other one
let loading = null

/**
 * Loads the logs of the page URL. It is the only place that replaces #logs.
 * With params, they become the query of the page URL first: in a new history entry, or in the current one with replace.
 * A live refresh is quiet: it shows no sign of loading and keeps the list where it is scrolled to.
 */
export async function loadLogs({ params, replace = false, isLive = false } = {}) {
  if (locked) return
  // the logs are about to change
  closeDetails()
  if (params) writeUrl(replace ? 'replaceState' : 'pushState', `?${params}`)

  controller?.abort()
  controller = new AbortController()
  const request = ++latestRequest
  loading = isLive ? 'live' : 'user'
  scheduleLive()
  if (!isLive) logs.setAttribute('aria-busy', 'true')

  const result = await loadFragment('logs', location.search, 'section[data-canonical-query]', 'The logs', controller.signal)
  // a newer request owns the page now
  if (request !== latestRequest) return

  loading = null
  showAccess('logs', result)
  replaceLogs(result.nodes, { keepScroll: isLive })
  logs.removeAttribute('aria-busy')
  startLiveInterval()

  const canonical = logs.querySelector(':scope > [data-canonical-query]')?.dataset.canonicalQuery
  if (canonical) {
    writeUrl('replaceState', canonical)
    fillForm()
  }

  if (result.denied || filterForm()) return
  // filters that were not requested yet, or that failed before and are worth another try now that the server answers
  if (result.ok || !filters.hasChildNodes()) loadFilters()
}

// the interval of the live refresh in milliseconds; 0 when it is off
let liveInterval = 0
// when the current interval started
let liveStart = 0
let liveTimer = 0

// whether text in the list was selected when the timer was set
let textWasSelected = false

// a refresh would drop the selection; text that is selected elsewhere does not matter
function isTextSelected() {
  const rows = logs.querySelector('.rows')
  const selection = getSelection()
  if (!rows || selection.isCollapsed) return false

  const list = document.createRange()
  list.selectNodeContents(rows)

  return Array.from({ length: selection.rangeCount }, (_, index) => selection.getRangeAt(index).cloneRange()).some((range) => {
    if (!range.intersectsNode(rows)) return false
    // only the part in the list counts: a selection can end where the list starts
    if (range.compareBoundaryPoints(Range.START_TO_START, list) < 0) range.setStart(rows, 0)
    if (range.compareBoundaryPoints(Range.END_TO_END, list) > 0) range.setEnd(rows, rows.childNodes.length)

    return range.toString().trim() !== ''
  })
}

const liveIsPaused = () => details.open || document.hidden || textWasSelected

// Sets the timer for the next live refresh, or none while there is a reason to wait.
// It is called whenever such a reason comes or goes.
function scheduleLive() {
  clearTimeout(liveTimer)
  textWasSelected = isTextSelected()
  showLive()
  if (!liveInterval || loading || liveIsPaused()) return

  liveTimer = setTimeout(() => {
    // the browser reports a selection only a moment after it is made
    if (isTextSelected()) scheduleLive()
    else loadLogs({ isLive: true })
  }, Math.max(0, liveStart + liveInterval - Date.now()))
}

function startLiveInterval() {
  liveStart = Date.now()
  scheduleLive()
}

// the rows stay as they are while one of them is read
function dropLiveRequest() {
  if (loading !== 'live') return

  controller.abort()
  latestRequest++
  loading = null
}

function stopLive() {
  liveInterval = 0
  liveSelect.value = '0'
  scheduleLive()
}

function showLive() {
  const paused = liveInterval > 0 && liveIsPaused()
  live.dataset.state = paused ? 'paused' : liveInterval ? 'on' : 'off'
  // "Off" and the interval are in the select next to it
  const text = paused ? 'Paused' : 'Live'
  // the same text again is not announced again
  if (liveState.textContent !== text) liveState.textContent = text
  // there is nothing to refresh before a login
  liveSelect.disabled = locked
}

let filtersController

async function loadFilters() {
  if (filtersController) return
  const current = new AbortController()
  filtersController = current

  const result = await loadFragment('filters', '', 'form#filter-form', 'The filters', current.signal)
  // the page was locked in the meantime
  if (filtersController !== current) return

  showAccess('filters', result)
  filters.replaceChildren(...result.nodes)
  fillForm()

  filtersController = undefined
}

// forgets the login and everything it has loaded; answers that are still on their way are ignored
function lock() {
  locked = true
  authorization = null

  controller?.abort()
  latestRequest++
  loading = null
  stopLive()
  filtersController?.abort()
  filtersController = undefined

  discardEdits()
  replaceLogs([])
  logs.removeAttribute('aria-busy')
  filters.replaceChildren()
  updateAccessDenied()
}

// starts over with the new credentials, on the page the URL describes
function unlock(header) {
  lock()
  locked = false
  authorization = header
  deniedFragments.clear()
  updateAccessDenied()

  // one request first: if it is denied, there is no second one. The filters follow the logs
  loadLogs()
}

let typingTimer = 0

function cancelTyping() {
  clearTimeout(typingTimer)
  typingTimer = 0
}

// the radio group that wrote the current history entry, and when; null for every other entry
let lastChoice = null

// Every change by the user: what was edited in the filters goes with it, then update edits the query.
// group is the name of the radio group that was changed: arrow keys choose every option on their way.
function change(update, group) {
  cancelTyping()
  const params = new URLSearchParams(location.search)
  const newSearch = applyEdits(params)

  if (update) update(params)
  else if (!newSearch) {
    showActiveFilters()
    return
  }

  // a new search starts at its first page, whatever page was asked for
  if (newSearch) params.delete('page')

  const now = performance.now()
  const replace = lastChoice !== null && lastChoice.group === group && now - lastChoice.time < choiceDelay
  lastChoice = group ? { group, time: now } : null

  loadLogs({ params, replace })
}

// drops what was typed and not sent
function discardEdits() {
  cancelTyping()
  editedFields.clear()
  typedPage = null
  customRange = false
  lastChoice = null
  filterForm()?.reset()
}

function reset() {
  discardEdits()
  const table = filters.querySelector('#filter-table')?.options[0]?.value ?? ''
  loadLogs({ params: new URLSearchParams({ table }) })
  fillForm()
}

function commitPage(input) {
  if (replacingLogs || typedPage === null) return
  typedPage = null
  const number = Number(input.value)
  if (!input.value || !Number.isInteger(number)) return

  const page = Math.min(Math.max(1, number), Number(input.dataset.max))
  change((params) => setPage(params, page))
}

// the details cover the page where there is no room for them beside the list
const smallScreen = matchMedia('(max-width: 900px), (max-height: 560px)')

// the position in the list of the log whose details are shown; null while they are closed
let shownLog = null

const logRow = (index) => logs.querySelector(`tr[data-row="${index}"]`)
const isOpenModal = (dialog) => dialog?.matches(':modal') ?? false

// from the button of a row, or a click anywhere in the row that selects no text
function openDetails(target) {
  const isRow = !target.closest('button, a') && getSelection().isCollapsed
  const row = isRow || target.closest('.open-details') ? target.closest('tr[data-row]') : null
  if (!row) return

  showDetails(Number(row.dataset.row))
  detailsTitle.focus({ preventScroll: true })
}

// opens the details of a log, or replaces those of another one
function showDetails(index) {
  const row = logRow(index)
  if (!row) return

  if (shownLog !== null) logRow(shownLog)?.removeAttribute('aria-current')
  shownLog = index
  row.setAttribute('aria-current', 'true')

  const count = logs.querySelectorAll('tr[data-row]').length
  const { content, dataset } = row.querySelector('template[data-details]')
  const hadFocus = details.contains(document.activeElement)

  // the level is a class of the row only if it is a known one
  details.className = row.className
  detailsTitle.querySelector('[data-title]').textContent = dataset.level || 'Log'
  detailsTitle.querySelector('[data-position]').textContent = ` log, ${index + 1} of ${count} on this page`
  details.querySelector('[data-action="previous"]').disabled = index === 0
  details.querySelector('[data-action="next"]').disabled = index === count - 1
  detailsContent.replaceChildren(content.cloneNode(true))
  copyStatus.textContent = ''
  formatTimes(details)

  if (!details.open) {
    openDialog()
    dropLiveRequest()
    scheduleLive()
  }
  details.scrollTop = 0
  row.scrollIntoView({ block: 'nearest' })
  // what had the focus is gone or disabled
  if (hadFocus && !document.activeElement.matches('#details :enabled')) detailsTitle.focus({ preventScroll: true })
}

function openDialog() {
  if (smallScreen.matches) details.showModal()
  else details.show()
}

function closeDetails() {
  if (shownLog === null) return

  const hadFocus = details.contains(document.activeElement)
  details.close()
  onDetailsClosed(hadFocus)
}

function onDetailsClosed(hadFocus) {
  const row = logRow(shownLog)
  shownLog = null
  row?.removeAttribute('aria-current')
  if (hadFocus) row?.querySelector('.open-details').focus({ preventScroll: true })
  detailsContent.replaceChildren()

  startLiveInterval()
}

// a date is shown shorter than it is
const fullText = (source) => source.dateTime ?? source.textContent

// The properties as a JSON object, with their JSON values as they are shown: numbers keep all their digits.
// A reader of JSON keeps one value per name, so a name that is taken gets a number: "Name (2)".
function propertiesAsJson(section) {
  const values = new Map()
  for (const property of section.querySelectorAll('[data-property]')) {
    const source = property.querySelector('[data-copy-source]')
    const isJson = property.querySelector('dd').hasAttribute('data-json')
    const text = fullText(source)
    const { property: name } = property.dataset
    let key = name
    for (let number = 2; values.has(key); number++) key = `${name} (${number})`
    values.set(key, isJson ? text.replaceAll('\n', '\n    ') : JSON.stringify(text))
  }

  return `{\n${[...values].map(([name, value]) => `    ${JSON.stringify(name)}: ${value}`).join(',\n')}\n}`
}

// for pages without navigator.clipboard, which browsers offer on https and localhost only
function copyWithoutClipboard(text) {
  const focused = document.activeElement
  const field = document.createElement('textarea')
  field.className = 'sr-only'
  field.value = text
  // a field changes line breaks: the text itself is what is copied
  field.addEventListener('copy', (event) => {
    event.preventDefault()
    event.clipboardData.setData('text/plain', text)
  })
  // in the dialog: nothing outside a modal one can take the focus
  details.append(field)
  field.select()
  const copied = document.execCommand('copy')
  field.remove()
  focused?.focus({ preventScroll: true })

  return copied
}

async function copyText(text) {
  try {
    await navigator.clipboard.writeText(text)
    return true
  } catch {
    // missing, or not allowed
    return copyWithoutClipboard(text)
  }
}

const copyMessageTime = 2000

async function copy(button) {
  const isJson = button.dataset.action === 'copy-json'
  const text = isJson
    ? propertiesAsJson(button.closest('[data-copy-properties]'))
    : fullText(button.closest('[data-copy-block]').querySelector('[data-copy-source]'))
  const copied = await copyText(text)

  const message = copied ? 'Copied' : 'Not copied'
  button.dataset.label ??= button.textContent
  button.textContent = message
  copyStatus.textContent = message
  clearTimeout(button.copyTimer)
  button.copyTimer = setTimeout(() => {
    button.textContent = button.dataset.label
    copyStatus.textContent = ''
  }, copyMessageTime)
}

// whether an element uses the up and down keys itself
function needsArrowKeys(element) {
  return isField(element) || (element.matches('pre') && element.scrollHeight > element.clientHeight)
}

const isField = (element) => element.matches('input, select, textarea') || element.isContentEditable
// nothing is typed into a radio button
const isTypedInto = (element) => isField(element) && element.type !== 'radio'

function onDetailsKey(event) {
  if (!details.open || isOpenModal(login) || event.defaultPrevented) return
  if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return

  // the search field is cleared with it
  if (event.key === 'Escape' && !isTypedInto(event.target)) {
    event.preventDefault()
    closeDetails()
    return
  }

  const step = { ArrowUp: -1, ArrowDown: 1 }[event.key]
  if (!step || needsArrowKeys(event.target)) return

  event.preventDefault()
  showDetails(shownLog + step)
}

function listenToDetails() {
  addEventListener('keydown', onDetailsKey)

  details.addEventListener('click', (event) => {
    const button = event.target.closest('[data-action]')
    const actions = {
      previous: () => showDetails(shownLog - 1),
      next: () => showDetails(shownLog + 1),
      close: closeDetails,
      copy: () => copy(button),
      'copy-json': () => copy(button),
    }
    actions[button?.dataset.action]?.()
  })

  // closed by the browser, for example with the back button of a phone
  details.addEventListener('close', () => {
    if (!details.open && shownLog !== null) onDetailsClosed(true)
  })

  smallScreen.addEventListener('change', () => {
    if (!details.open) return

    const focused = document.activeElement
    details.close()
    openDialog()
    if (details.contains(focused)) focused.focus({ preventScroll: true })
  })
}

function listenToLive() {
  liveSelect.addEventListener('change', () => {
    liveInterval = Number(liveSelect.value) * 1000
    startLiveInterval()
  })

  document.addEventListener('visibilitychange', scheduleLive)

  document.addEventListener('selectionchange', () => {
    const isSelected = isTextSelected()
    if (isSelected === textWasSelected) return

    if (isSelected) {
      dropLiveRequest()
      scheduleLive()
    } else startLiveInterval()
  })
}

function listen() {
  filters.addEventListener('submit', (event) => {
    event.preventDefault()
    change((params) => params.delete('page'))
  })

  // these are chosen and not typed: their change event follows at once
  const isChoice = (field) => field.matches('select, [type="radio"]')

  filters.addEventListener('input', (event) => {
    // the sort is no filter: a change of it keeps the page
    if (event.target.name === 'sort') return

    editedFields.add(event.target)
    if (isChoice(event.target)) return

    cancelTyping()
    typingTimer = setTimeout(() => change(), typingDelay)
  })

  filters.addEventListener('change', (event) => {
    if (event.target.name === 'sort') {
      const [sortOn, sortBy] = event.target.value.split(':')
      change((params) => {
        params.set('sortOn', sortOn)
        params.set('sortBy', sortBy)
      })
    } else if (event.target.type === 'radio') change(undefined, event.target.name)
    else if (isChoice(event.target)) change()
  })

  filters.addEventListener('click', (event) => {
    if (event.target.closest('[data-action="reset"]')) reset()

    const toggle = event.target.closest('[data-action="filters"]')
    toggle?.setAttribute('aria-expanded', toggle.getAttribute('aria-expanded') !== 'true')
  })

  logs.addEventListener('click', (event) => {
    // other buttons and modifier keys open links in a new tab or window: that stays with the browser
    if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return

    const link = event.target.closest('a[data-page]')
    if (link) {
      event.preventDefault()
      change((params) => setPage(params, Number(link.dataset.page)))
      return
    }

    const badge = event.target.closest('button[data-level]')
    if (badge) {
      change((params) => {
        params.set('level', badge.dataset.level)
        params.delete('page')
      })
      fillForm()
      return
    }

    openDetails(event.target)
  })

  logs.addEventListener('input', (event) => {
    if (event.target.name === 'page') typedPage = event.target.value
  })

  // a number that was carried over a reload was not typed into the new field: no change event reports it
  logs.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.name === 'page') commitPage(event.target)
  })

  logs.addEventListener('focusout', (event) => {
    // the field keeps the focus when only the window loses it: nothing to commit then
    if (event.target.name === 'page' && document.activeElement !== event.target) commitPage(event.target)
  })

  logs.addEventListener('change', (event) => {
    const { name, value } = event.target

    if (name === 'entriesPerPage') {
      change((params) => {
        params.set(name, value)
        params.delete('page')
      })
    } else if (name === 'page') {
      commitPage(event.target)
    }
  })

  addEventListener('keydown', (event) => {
    if (event.key !== '/' || event.ctrlKey || event.metaKey || event.altKey) return
    if (isTypedInto(event.target)) return
    const search = filters.querySelector('#filter-search')
    if (!search || isOpenModal(details) || isOpenModal(login)) return

    event.preventDefault()
    search.focus()
    search.select()
  })

  addEventListener('popstate', () => {
    discardEdits()
    fillForm()
    loadLogs()
  })
}

const forbiddenMessage =
  'You are not logged in or you do not have enough permissions to perform the requested operation'

const loginError = login?.querySelector('[role="alert"]')
const userInput = login?.querySelector('#login-user')
const passwordInput = login?.querySelector('#login-password')
const tokenInput = login?.querySelector('#login-token')

// the fields are for logging in; who is logged in can only change that
function updateLogin() {
  const loggedIn = authorization !== null
  const fields = login.querySelector('fieldset')
  const loggedOut = fields.disabled && !loggedIn
  fields.disabled = loggedIn
  login.querySelector('[type="submit"]').hidden = loggedIn
  login.querySelector('[data-action="change"]').hidden = !loggedIn
  // the button that had the focus is gone
  if (login.open && loggedOut) focusLogin()
}

function focusLogin() {
  const empty = [...login.querySelectorAll('input:enabled')].find((input) => !input.value)
  empty?.focus()
}

function showLogin(error = '') {
  updateLogin()
  if (!login.open) {
    if (userInput) userInput.value = inSession((storage) => storage.getItem(userKey)) ?? ''
    login.showModal()
    focusLogin()
  }
  // written once the dialog is open, so that it is announced
  loginError.textContent = error
}

function basicHeader(user, password) {
  // btoa takes one character per byte
  const bytes = new TextEncoder().encode(`${user}:${password}`)

  return `Basic ${btoa(String.fromCharCode(...bytes))}`
}

function tokenError(token) {
  try {
    const parts = token.split('.')
    if (parts.length !== 3) return 'Token invalid'

    const payload = atob(parts[1].replaceAll('-', '+').replaceAll('_', '/'))
    const { exp } = JSON.parse(new TextDecoder().decode(Uint8Array.from(payload, (char) => char.charCodeAt(0))))

    return exp && exp * 1000 <= Date.now() ? 'Token expired' : ''
  } catch {
    return 'Token invalid'
  }
}

// the token that the user was warned about
let warnedToken = null

// only a warning: whether the token is accepted is up to the server
function checkToken() {
  const token = authorization?.slice('Bearer '.length)
  if (!token || token === warnedToken) return

  const error = tokenError(token)
  if (!error) return

  warnedToken = token
  showWarning(
    'Auth validation',
    `Your authorization data could be invalid, we noticed the following errors: ${error}`,
  )
}

function showWarning(title, message) {
  const warning = document.createElement('section')
  warning.className = 'warning'
  const heading = document.createElement('h2')
  heading.textContent = title
  const text = document.createElement('p')
  text.textContent = message
  const dismiss = document.createElement('button')
  dismiss.type = 'button'
  dismiss.textContent = 'Dismiss'
  dismiss.addEventListener('click', () => warning.remove())
  warning.append(heading, text, dismiss)

  notifications.replaceChildren(warning)
}

// null for a token that no request can carry
function bearerHeader(token) {
  const header = `Bearer ${token}`
  try {
    new Headers({ Authorization: header })
    return token.trim() ? header : null
  } catch {
    return null
  }
}

function logIn() {
  let header
  if (tokenInput) {
    const token = tokenInput.value.trim()
    header = bearerHeader(token)
    if (!header) {
      loginError.textContent = token
        ? 'This token has characters that a token cannot have. Copy it again.'
        : 'Enter a token.'
      tokenInput.focus()
      return
    }
    inSession((storage) => storage.setItem(jwtKey, token))
  } else {
    inSession((storage) => storage.setItem(userKey, userInput.value))
    header = basicHeader(userInput.value, passwordInput.value)
  }

  login.close()
  notifications.replaceChildren()
  warnedToken = null
  unlock(header)
  if (tokenInput) checkToken()
}

function changeLogin() {
  inSession((storage) => storage.removeItem(jwtKey))
  inSession((storage) => storage.removeItem(userKey))
  notifications.replaceChildren()
  lock()

  login.querySelector('form').reset()
  updateLogin()
}

function listenToLogin() {
  authorizeButton.addEventListener('click', () => showLogin())
  login.querySelector('[data-action="change"]').addEventListener('click', changeLogin)
  login.querySelector('[data-action="close"]').addEventListener('click', () => login.close())

  login.querySelector('form').addEventListener('submit', (event) => {
    event.preventDefault()
    logIn()
  })

  login.addEventListener('close', () => {
    // secrets do not stay in the page
    login.querySelector('form').reset()
    loginError.textContent = ''
    // the browser gives the focus back, unless nothing had it or that is gone
    const focused = document.activeElement
    if (focused === document.body || login.contains(focused)) authorizeButton.focus()
  })

  if (tokenInput) setInterval(checkToken, 60_000)
}

const themeButton = document.querySelector('[data-action="theme"]')

// 'light', 'dark', or nothing to follow the system
function showTheme(theme) {
  if (theme) document.documentElement.dataset.theme = theme
  else delete document.documentElement.dataset.theme
  themeButton.querySelector('span').textContent = theme ? `: ${theme}` : ''
}

function storeTheme(theme) {
  try {
    if (theme) localStorage.setItem(themeKey, theme)
    else localStorage.removeItem(themeKey)
  } catch {
    // the choice lasts until the page is left
  }
}

// the first click changes what is seen, the second one changes it back, the third one follows the system again
function nextTheme(theme) {
  const [system, other] = matchMedia('(prefers-color-scheme: dark)').matches ? ['dark', 'light'] : ['light', 'dark']
  if (!theme) return other

  return theme === other ? system : null
}

function start() {
  // serilog-ui-theme.js has read the stored one
  showTheme(document.documentElement.dataset.theme)
  themeButton.addEventListener('click', () => {
    const theme = nextTheme(document.documentElement.dataset.theme)
    storeTheme(theme)
    showTheme(theme)
  })

  timeZoneButton.addEventListener('click', toggleTimeZone)

  listen()
  listenToDetails()
  listenToLive()
  stopLive()

  if (!login) {
    updateAccessDenied()
    if (locked) return

    loadFilters()
    loadLogs()
    return
  }

  listenToLogin()
  const header = tokenInput && bearerHeader(inSession((storage) => storage.getItem(jwtKey)) ?? '')
  if (header) {
    unlock(header)
    checkToken()
  } else if (tokenInput || locked) {
    lock()
    showLogin()
  } else {
    // Basic: the server may accept local requests without credentials, which only an attempt can tell
    unlock(null)
  }
}

start()
