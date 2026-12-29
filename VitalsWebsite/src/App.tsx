import { useEffect, useRef, useState } from 'react'
import './App.css'

const GITHUB_RELEASE = 'https://github.com/CodeWithAi-Beep/Vitals/releases/latest'

const features = [
  {
    number: '01',
    title: 'See the whole PC',
    text: 'Live CPU, GPU and memory telemetry, per-app VRAM, and ranked app usage in one calm place.',
    icon: '◫',
  },
  {
    number: '02',
    title: 'Clean on your terms',
    text: 'Everyday and Deep clean show measured results first. Optional Auto clean every 6, 12 or 24 hours touches only safe Everyday items.',
    icon: '◎',
  },
  {
    number: '03',
    title: 'Change only what you choose',
    text: 'Startup, Optimize, Gaming mode and Vitals Shield wait for your review, confirmation, and every reversible change lands in History.',
    icon: '✓',
  },
]

const pages = [
  ['Dashboard', 'Health ring and live resource wells'],
  ['Memory', 'RAM by app and process X-ray'],
  ['CPU usage', 'See what is using the CPU and calm it'],
  ['GPU usage', 'Live 3D load, VRAM and apps using it'],
  ['Startup', 'Choose sign-in apps with confidence'],
  ['Cleanup', 'Everyday / Deep clean and Auto clean'],
  ['Gaming', 'Live HUD, smart boost and automatic help'],
  ['Vitals Shield', 'Protection status, scans and install watch'],
]

function App() {
  const [menuOpen, setMenuOpen] = useState(false)
  const [activeTab, setActiveTab] = useState('overview')
  const [pulse, setPulse] = useState(92)
  const heroRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    if (reducedMotion) return

    const hero = heroRef.current
    if (!hero) return

    const handleMove = (event: PointerEvent) => {
      const rect = hero.getBoundingClientRect()
      const x = (event.clientX - rect.left) / rect.width - 0.5
      const y = (event.clientY - rect.top) / rect.height - 0.5
      hero.style.setProperty('--mx', `${x * 9}deg`)
      hero.style.setProperty('--my', `${y * -7}deg`)
    }

    const reset = () => {
      hero.style.setProperty('--mx', '0deg')
      hero.style.setProperty('--my', '0deg')
    }

    hero.addEventListener('pointermove', handleMove)
    hero.addEventListener('pointerleave', reset)
    return () => {
      hero.removeEventListener('pointermove', handleMove)
      hero.removeEventListener('pointerleave', reset)
    }
  }, [activeTab])

  useEffect(() => {
    const elements = document.querySelectorAll('[data-reveal]')
    const observer = new IntersectionObserver(
      (entries) => {
        entries.forEach((entry) => {
          if (entry.isIntersecting) {
            entry.target.classList.add('is-visible')
            observer.unobserve(entry.target)
          }
        })
      },
      { threshold: 0.12 },
    )
    elements.forEach((element) => observer.observe(element))
    return () => observer.disconnect()
  }, [activeTab])

  useEffect(() => {
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    if (reducedMotion) return
    const interval = window.setInterval(() => {
      setPulse((current) => {
        const next = current + (Math.random() > 0.48 ? 1 : -1)
        return Math.min(94, Math.max(89, next))
      })
    }, 2800)
    return () => window.clearInterval(interval)
  }, [])

  const closeMenu = () => setMenuOpen(false)

  return (
    <div className="site-shell">
      <header className="nav">
        <a className="brand" href="#top" aria-label="Vitals home">
          <img src="./assets/app-icon.png" alt="" />
          <span>Vitals</span>
        </a>
        <button
          className="menu-button"
          type="button"
          aria-label="Toggle navigation"
          aria-expanded={menuOpen}
          onClick={() => setMenuOpen((open) => !open)}
        >
          <span />
          <span />
        </button>
        <nav className={menuOpen ? 'nav-links open' : 'nav-links'} aria-label="Main navigation">
          {[
            ['overview', 'Overview'],
            ['features', 'Features'],
            ['pulse', 'System Pulse'],
            ['gaming', 'Gaming'],
            ['safety', 'Safety'],
          ].map(([tab, label]) => (
            <button
              key={tab}
              id={`tab-${tab}`}
              className={activeTab === tab ? 'active' : ''}
              type="button"
              aria-pressed={activeTab === tab}
              onClick={() => {
                setActiveTab(tab)
                closeMenu()
              }}
            >
              {label}
            </button>
          ))}
        </nav>
        <a className="nav-download" href="./assets/Vitals-2.0.0-Setup.exe" download>
          Download
          <span aria-hidden="true">↓</span>
        </a>
      </header>

      <main id="top">
        <div
          id="content-panel"
          className="tab-panel"
          aria-live="polite"
          aria-label={`${activeTab} content`}
        >
        {activeTab === 'overview' && <>
        <section className="hero-section">
          <div className="hero-orb orb-one" />
          <div className="hero-orb orb-two" />
          <div className="hero-copy" data-reveal>
            <div className="eyebrow"><span /> Smart PC care. Fully in your control.</div>
            <h1>Know your PC.<br /><em>Care for it calmly.</em></h1>
            <p className="hero-lede">
              Understand performance, clean with confidence, and keep every change reversible—
              without silent tweaks or risky one-click tools.
            </p>
            <div className="hero-actions">
              <a className="button primary" href="./assets/Vitals-2.0.0-Setup.exe" download>
                <span>Download for Windows</span>
                <b aria-hidden="true">↓</b>
              </a>
              <button className="button secondary" type="button" onClick={() => setActiveTab('features')}>Explore Vitals <span aria-hidden="true">↘</span></button>
            </div>
            <div className="release-meta">
              <span className="status-dot" /> Free <i /> v2.0.0 <i /> Windows 10 / 11
            </div>
          </div>

          <div className="hero-visual" ref={heroRef} data-reveal>
            <div className="ambient-ring ring-one" />
            <div className="ambient-ring ring-two" />
            <div className="device">
              <div className="device-top">
                <div className="device-brand">
                  <img src="./assets/app-icon.png" alt="" />
                  <span>Vitals</span>
                </div>
                <div className="device-tools"><span>Dashboard</span><span>⌘ K</span></div>
              </div>
              <div className="device-body">
                <aside className="device-sidebar">
                  <span className="active">▦</span>
                  <span>◫</span>
                  <span>◇</span>
                  <span>♢</span>
                  <span>◎</span>
                </aside>
                <div className="dashboard">
                  <div className="dash-heading">
                    <div><small>System health</small><strong>Looking good</strong></div>
                    <span className="live-pill"><i /> LIVE</span>
                  </div>
                  <div className="dash-grid">
                    <div className="health-card">
                      <div className="health-ring" style={{ '--health': `${pulse * 3.6}deg` } as React.CSSProperties}>
                        <div><strong>{pulse}</strong><small>HEALTH</small></div>
                      </div>
                      <div className="health-caption"><span>System Pulse</span><small>10 areas checked</small></div>
                    </div>
                    <div className="metric-card">
                      <div className="metric-head"><span>Memory</span><strong>48%</strong></div>
                      <svg viewBox="0 0 180 54" role="img" aria-label="Memory usage trend">
                        <defs><linearGradient id="area" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stopColor="#55e6bd" stopOpacity=".42"/><stop offset="1" stopColor="#55e6bd" stopOpacity="0"/></linearGradient></defs>
                        <path d="M0 45 C28 42 36 20 63 28 S95 48 116 31 S151 10 180 17 L180 54 L0 54Z" fill="url(#area)" />
                        <path d="M0 45 C28 42 36 20 63 28 S95 48 116 31 S151 10 180 17" fill="none" stroke="#55e6bd" strokeWidth="2" />
                      </svg>
                      <small>7.7 GB in use</small>
                    </div>
                    <div className="metric-card warm">
                      <div className="metric-head"><span>CPU</span><strong>18%</strong></div>
                      <div className="bars" aria-hidden="true">{[38,52,34,66,44,72,58,48,76,62,84,69].map((height, index) => <i key={index} style={{ height: `${height}%` }} />)}</div>
                    </div>
                    <div className="metric-card gpu">
                      <div className="metric-head"><span>GPU 3D</span><strong>12%</strong></div>
                      <div className="gpu-line"><span /><i /></div>
                      <small>RTX route verified</small>
                    </div>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </section>

        <section className="proof-strip" aria-label="Product highlights">
          <div><span>Windows 10 / 11</span><small>Native, lightweight WPF</small></div>
          <div><span>No silent changes</span><small>Review before every action</small></div>
          <div><span>Reversible</span><small>Verified Undo Center</small></div>
          <div><span>Private by design</span><small>Reports stay on your PC</small></div>
        </section>
        </>}

        {activeTab === 'features' && <>
        <section className="feature-section" id="features">
          <div className="section-heading" data-reveal>
            <div>
              <span className="section-kicker">The Vitals approach</span>
              <h2>Clarity before control.</h2>
            </div>
            <p>Vitals gives you measured information, plain-language guidance, and a clear choice—never a black-box “fix.”</p>
          </div>
          <div className="feature-grid">
            {features.map((feature) => (
              <article className="feature-card" key={feature.number} data-reveal>
                <div className="feature-number">{feature.number}</div>
                <div className="feature-icon">{feature.icon}</div>
                <h3>{feature.title}</h3>
                <p>{feature.text}</p>
              </article>
            ))}
          </div>
        </section>
        <section className="pages-section">
          <div className="section-heading" data-reveal>
            <div>
              <span className="section-kicker">Everything you need</span>
              <h2>One calm control centre.</h2>
            </div>
          </div>
          <div className="pages-grid">
            {pages.map(([name, detail], index) => (
              <article key={name} data-reveal style={{ '--delay': `${index * 35}ms` } as React.CSSProperties}>
                <span>{String(index + 1).padStart(2, '0')}</span>
                <div><strong>{name}</strong><small>{detail}</small></div>
                <i aria-hidden="true">↗</i>
              </article>
            ))}
          </div>
        </section>
        </>}

        {activeTab === 'pulse' && <>
        <section className="pulse-section" id="pulse">
          <div className="pulse-copy" data-reveal>
            <span className="section-kicker">System Pulse</span>
            <h2>One check.<br /><em>The whole story.</em></h2>
            <p>Pulse scores the PC and explains every finding in calm, practical language. It is read-only: it measures, it never changes.</p>
            <ul className="check-list">
              <li><span>✓</span> Memory and processor</li>
              <li><span>✓</span> Storage and temperatures</li>
              <li><span>✓</span> Startup and protection</li>
              <li><span>✓</span> Updates, network and battery</li>
            </ul>
          </div>
          <div className="pulse-panel" data-reveal>
            <div className="pulse-header">
              <div><small>Whole-system check</small><strong>System Pulse</strong></div>
              <span>Just now</span>
            </div>
            <div className="pulse-body">
              <div className="pulse-score">
                <div className="pulse-ring" style={{ '--health': `${pulse * 3.6}deg` } as React.CSSProperties}>
                  <div><strong>{pulse}</strong><small>/ 100</small></div>
                </div>
                <h3>Running great</h3>
                <p>No urgent changes found</p>
              </div>
              <div className="pulse-results">
                {[
                  ['Memory', '48% used', 'good'],
                  ['Processor', '18% average', 'good'],
                  ['Storage', '342 GB free', 'good'],
                  ['Startup', '6 enabled', 'check'],
                  ['Vitals Shield', '5 of 5 on', 'good'],
                  ['Network', '24 ms latency', 'good'],
                ].map(([name, value, state]) => (
                  <div className="pulse-row" key={name}>
                    <span className={state === 'check' ? 'check-state' : ''}>{state === 'check' ? '!' : '✓'}</span>
                    <b>{name}</b>
                    <small>{value}</small>
                  </div>
                ))}
              </div>
            </div>
          </div>
        </section>
        </>}

        {activeTab === 'gaming' && <>
        <section className="gaming-section" id="gaming">
          <div className="gaming-panel" data-reveal>
            <div className="hud-top">
              <div><small>Gaming session</small><strong>Performance guard</strong></div>
              <div className="hud-live"><i /> LIVE</div>
            </div>
            <div className="hud-grid">
              <div><small>CPU</small><strong>42%</strong><span className="tiny-line cpu" /></div>
              <div><small>GPU 3D</small><strong>78%</strong><span className="tiny-line gpu" /></div>
              <div><small>Memory</small><strong>9.8 GB</strong><span className="tiny-line ram" /></div>
              <div><small>Latency</small><strong>18 ms</strong><span className="tiny-line latency" /></div>
            </div>
            <div className="preflight">
              <span>Pre-flight</span>
              <div><i>✓</i><b>Game Mode</b><small>On</small></div>
              <div><i>✓</i><b>Right GPU</b><small>RTX routed</small></div>
              <div><i>✓</i><b>Power plan</b><small>Ready</small></div>
            </div>
          </div>
          <div className="gaming-copy" data-reveal>
            <span className="section-kicker">Gaming mode</span>
            <h2>Ready to play.<br /><em>Built to return to normal.</em></h2>
            <p>Automatic help boosts when your game starts, frees idle memory every 5, 10, 15 or 30 minutes, and restores every change when you end the session.</p>
            <div className="gaming-tags">
              <span>Live HUD + VRAM</span>
              <span>Automatic help</span>
              <span>Reversible boost</span>
            </div>
          </div>
        </section>

        </>}

        {activeTab === 'safety' && <>
        <section className="safety-section" id="safety">
          <div className="safety-copy" data-reveal>
            <span className="section-kicker">Safety first</span>
            <h2>You stay in control.</h2>
            <p>No administrative changes happen without an elevation prompt. Cleanup targets disposable data, Auto clean never touches the Recycle Bin, Deep clean items or anything marked CAREFUL, and every reversible change appears in History.</p>
          </div>
          <div className="safety-cards" data-reveal>
            <article>
              <span className="shield">✓</span>
              <div><small>Before cleanup</small><strong>Measured. Reviewed.</strong></div>
            </article>
            <article>
              <span className="shield">↶</span>
              <div><small>After every change</small><strong>Restore from History.</strong></div>
            </article>
            <article>
              <span className="shield">⌂</span>
              <div><small>Your data</small><strong>Reports stay local.</strong></div>
            </article>
          </div>
        </section>

        <section className="final-download" data-reveal>
          <div className="final-glow" />
          <img src="./assets/app-icon.png" alt="" />
          <h2>A healthier PC starts with clarity.</h2>
          <p>Download Vitals 2.0.0 for Windows 10 and 11.</p>
          <a className="button primary" href="./assets/Vitals-2.0.0-Setup.exe" download>
            <span>Download Vitals 2.0.0</span>
            <b aria-hidden="true">↓</b>
          </a>
          <small>61 MB installer · Per-user install · No runtime download</small>
          <a className="release-fallback" href={GITHUB_RELEASE} target="_blank" rel="noreferrer">View release on GitHub ↗</a>
        </section>
        </>}
        </div>
      </main>

      <footer>
        <a className="brand" href="#top">
          <img src="./assets/app-icon.png" alt="" />
          <span>Vitals</span>
        </a>
        <p>Smart PC care, with you in control.</p>
        <a href="https://github.com/CodeWithAi-Beep/Vitals" target="_blank" rel="noreferrer">GitHub ↗</a>
      </footer>
    </div>
  )
}

export default App
