import { FormEvent, useCallback, useEffect, useState } from 'react';
import {
  api,
  session,
  type AuthResponse,
  type DashboardStats,
  type Order,
  type Product,
} from './api/client';

const DEMO_USERS = [
  { email: 'admin@warehouse.local', label: 'Admin' },
  { email: 'manager@warehouse.local', label: 'Manager' },
  { email: 'operator@warehouse.local', label: 'Operator' },
  { email: 'viewer@warehouse.local', label: 'Viewer (read-only)' },
];

const ORDER_STATUSES = ['Pending', 'Approved', 'Picking', 'Shipped', 'Delivered', 'Cancelled'];
const eur = (value: number) =>
  value.toLocaleString('en-GB', { style: 'currency', currency: 'EUR' });

export default function App() {
  const [user, setUser] = useState<AuthResponse | null>(session.user);
  const [stats, setStats] = useState<DashboardStats | null>(null);
  const [products, setProducts] = useState<Product[]>([]);
  const [orders, setOrders] = useState<Order[]>([]);
  const [lowStock, setLowStock] = useState<Product[]>([]);
  const [productSearch, setProductSearch] = useState('');
  const [lowStockOnly, setLowStockOnly] = useState(false);
  const [orderStatus, setOrderStatus] = useState('');
  const [orderSearch, setOrderSearch] = useState('');
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');

  const canWrite = user !== null && user.role !== 'Viewer';
  const canManageProducts = user !== null && (user.role === 'Admin' || user.role === 'Manager');

  const refresh = useCallback(async () => {
    if (!session.token) return;
    try {
      const [s, p, o, low] = await Promise.all([
        api.stats(),
        api.products(productSearch, lowStockOnly),
        api.orders(orderStatus, orderSearch),
        api.lowStock(),
      ]);
      setStats(s);
      setProducts(p.items);
      setOrders(o.items);
      setLowStock(low);
      setError('');
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Failed to load data');
      if (!session.token) setUser(null);
    }
  }, [productSearch, lowStockOnly, orderStatus, orderSearch]);

  useEffect(() => {
    void refresh();
  }, [refresh, user]);

  async function handleLogin(email: string, password: string) {
    const auth = await api.login(email, password);
    session.save(auth);
    setUser(auth);
  }

  function logout() {
    session.clear();
    setUser(null);
  }

  async function run(action: () => Promise<unknown>, success: string) {
    try {
      await action();
      setNotice(success);
      setError('');
      await refresh();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Action failed');
      setNotice('');
    }
  }

  if (!user) return <LoginPage onLogin={handleLogin} />;

  return (
    <div className="layout">
      <header className="topbar">
        <div>
          <h1>Warehouse &amp; Orders</h1>
          <p className="subtitle">Inventory, stock movements and order workflow</p>
        </div>
        <div className="user-box">
          <span>
            {user.fullName} · <strong>{user.role}</strong>
          </span>
          <button className="btn btn-ghost" onClick={logout}>
            Sign out
          </button>
        </div>
      </header>

      {error && <div className="alert alert-error">{error}</div>}
      {notice && <div className="alert alert-ok">{notice}</div>}

      {stats && (
        <section className="cards">
          <StatCard label="Products" value={String(stats.totalProducts)} />
          <StatCard label="Low-stock alerts" value={String(stats.lowStockProducts)} tone="warn" />
          <StatCard label="Pending orders" value={String(stats.pendingOrders)} />
          <StatCard label="Orders in progress" value={String(stats.ordersInProgress)} />
          <StatCard label="Inventory value" value={eur(stats.inventoryValue)} />
          <StatCard label="Open orders value" value={eur(stats.openOrdersValue)} />
        </section>
      )}

      <section className="panel">
        <div className="panel-head">
          <h2>Products &amp; stock</h2>
          <div className="filters">
            <input
              placeholder="Search SKU or name…"
              value={productSearch}
              onChange={(e) => setProductSearch(e.target.value)}
            />
            <label className="check">
              <input
                type="checkbox"
                checked={lowStockOnly}
                onChange={(e) => setLowStockOnly(e.target.checked)}
              />
              Low stock only
            </label>
          </div>
        </div>
        <table>
          <thead>
            <tr>
              <th>SKU</th>
              <th>Name</th>
              <th>Category</th>
              <th>Price</th>
              <th>Stock</th>
              <th>Reorder at</th>
              <th>Status</th>
              {canWrite && <th>Adjust</th>}
            </tr>
          </thead>
          <tbody>
            {products.map((p) => (
              <tr key={p.id} className={p.isLowStock ? 'row-warn' : ''}>
                <td className="mono">{p.sku}</td>
                <td>{p.name}</td>
                <td>{p.category}</td>
                <td>{eur(p.unitPrice)}</td>
                <td>
                  {p.stockQuantity} {p.unit}
                </td>
                <td>{p.reorderLevel}</td>
                <td>
                  {p.isLowStock ? (
                    <span className="badge badge-warn">Low stock</span>
                  ) : (
                    <span className="badge badge-ok">OK</span>
                  )}
                </td>
                {canWrite && (
                  <td className="actions">
                    <button
                      className="btn btn-small"
                      onClick={() =>
                        run(() => api.adjustStock(p.id, 10, 'Manual inbound from dashboard'), `+10 ${p.sku}`)
                      }
                    >
                      +10
                    </button>
                    <button
                      className="btn btn-small"
                      onClick={() =>
                        run(() => api.adjustStock(p.id, -1, 'Manual outbound from dashboard'), `-1 ${p.sku}`)
                      }
                    >
                      −1
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
        {canManageProducts && <NewProductForm onCreate={(body) => run(() => api.createProduct(body), 'Product created')} />}
        {!canWrite && <p className="hint">Viewer role is read-only: write actions are hidden and rejected by the API.</p>}
      </section>

      <section className="panel">
        <div className="panel-head">
          <h2>Orders</h2>
          <div className="filters">
            <input
              placeholder="Search customer or order no…"
              value={orderSearch}
              onChange={(e) => setOrderSearch(e.target.value)}
            />
            <select value={orderStatus} onChange={(e) => setOrderStatus(e.target.value)}>
              <option value="">All statuses</option>
              {ORDER_STATUSES.map((s) => (
                <option key={s} value={s}>
                  {s}
                </option>
              ))}
            </select>
          </div>
        </div>
        <table>
          <thead>
            <tr>
              <th>Order</th>
              <th>Customer</th>
              <th>Items</th>
              <th>Total</th>
              <th>Status</th>
              <th>Created by</th>
              {canWrite && <th>Next step</th>}
            </tr>
          </thead>
          <tbody>
            {orders.map((o) => (
              <tr key={o.id}>
                <td className="mono">{o.orderNumber}</td>
                <td>{o.customerName}</td>
                <td>{o.items.map((i) => `${i.productSku} × ${i.quantity}`).join(', ')}</td>
                <td>{eur(o.totalAmount)}</td>
                <td>
                  <span className={`badge badge-${o.status.toLowerCase()}`}>{o.status}</span>
                </td>
                <td>{o.createdBy}</td>
                {canWrite && (
                  <td className="actions">
                    {o.nextStatuses.map((next) => (
                      <button
                        key={next}
                        className={`btn btn-small ${next === 'Cancelled' ? 'btn-danger' : ''}`}
                        onClick={() =>
                          run(
                            () => api.changeOrderStatus(o.id, next),
                            `${o.orderNumber} → ${next}`,
                          )
                        }
                      >
                        {next}
                      </button>
                    ))}
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
        {canWrite && (
          <NewOrderForm
            products={products}
            onCreate={(customer, productId, quantity) =>
              run(() => api.createOrder(customer, productId, quantity), 'Order created (Pending)')
            }
          />
        )}
        <p className="hint">
          Approving an order deducts stock; cancelling an approved order returns it. Every change is
          written to the order audit history.
        </p>
      </section>

      <section className="panel">
        <h2>Low-stock alerts ({lowStock.length})</h2>
        {lowStock.length === 0 ? (
          <p className="hint">Nothing below reorder level.</p>
        ) : (
          <ul className="alert-list">
            {lowStock.map((p) => (
              <li key={p.id}>
                <span className="mono">{p.sku}</span> {p.name} — {p.stockQuantity} left, reorder at{' '}
                {p.reorderLevel}
              </li>
            ))}
          </ul>
        )}
      </section>

      <footer className="footer">
        Personal portfolio project by Antonios Nianias · Thessaloniki, Greece · ASP.NET Core + React
      </footer>
    </div>
  );
}

function StatCard({ label, value, tone }: { label: string; value: string; tone?: string }) {
  return (
    <div className={`card ${tone === 'warn' ? 'card-warn' : ''}`}>
      <span className="card-label">{label}</span>
      <span className="card-value">{value}</span>
    </div>
  );
}

function LoginPage({ onLogin }: { onLogin: (email: string, password: string) => Promise<void> }) {
  const [email, setEmail] = useState('admin@warehouse.local');
  const [password, setPassword] = useState('Demo123!');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError('');
    try {
      await onLogin(email, password);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Login failed');
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="login-wrap">
      <form className="login-card" onSubmit={submit}>
        <h1>Warehouse &amp; Orders</h1>
        <p className="subtitle">
          Management dashboard — personal project by Antonios Nianias, Thessaloniki, Greece.
        </p>
        <label>
          Email
          <input value={email} onChange={(e) => setEmail(e.target.value)} required />
        </label>
        <label>
          Password
          <input
            type="password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            required
          />
        </label>
        {error && <div className="alert alert-error">{error}</div>}
        <button className="btn btn-primary" disabled={busy}>
          {busy ? 'Signing in…' : 'Sign in'}
        </button>
        <div className="demo-box">
          <p>Demo accounts (password Demo123!):</p>
          <div className="demo-buttons">
            {DEMO_USERS.map((u) => (
              <button
                key={u.email}
                type="button"
                className="btn btn-small"
                onClick={() => {
                  setEmail(u.email);
                  setPassword('Demo123!');
                }}
              >
                {u.label}
              </button>
            ))}
          </div>
        </div>
      </form>
    </div>
  );
}

function NewProductForm({ onCreate }: { onCreate: (body: unknown) => void }) {
  const [sku, setSku] = useState('');
  const [name, setName] = useState('');
  const [category, setCategory] = useState('Doors');
  const [price, setPrice] = useState('10');
  const [stock, setStock] = useState('50');
  const [reorder, setReorder] = useState('10');

  return (
    <form
      className="inline-form"
      onSubmit={(e) => {
        e.preventDefault();
        onCreate({
          sku,
          name,
          category,
          unit: 'pcs',
          unitPrice: Number(price),
          initialStock: Number(stock),
          reorderLevel: Number(reorder),
        });
        setSku('');
        setName('');
      }}
    >
      <strong>New product</strong>
      <input placeholder="SKU" value={sku} onChange={(e) => setSku(e.target.value)} required />
      <input placeholder="Name" value={name} onChange={(e) => setName(e.target.value)} required />
      <input placeholder="Category" value={category} onChange={(e) => setCategory(e.target.value)} required />
      <input placeholder="Price €" type="number" min="0" step="0.01" value={price} onChange={(e) => setPrice(e.target.value)} />
      <input placeholder="Stock" type="number" min="0" value={stock} onChange={(e) => setStock(e.target.value)} />
      <input placeholder="Reorder" type="number" min="0" value={reorder} onChange={(e) => setReorder(e.target.value)} />
      <button className="btn btn-primary">Add</button>
    </form>
  );
}

function NewOrderForm({
  products,
  onCreate,
}: {
  products: Product[];
  onCreate: (customer: string, productId: number, quantity: number) => void;
}) {
  const [customer, setCustomer] = useState('');
  const [productId, setProductId] = useState('');
  const [quantity, setQuantity] = useState('1');

  return (
    <form
      className="inline-form"
      onSubmit={(e) => {
        e.preventDefault();
        onCreate(customer, Number(productId || products[0]?.id), Number(quantity));
        setCustomer('');
      }}
    >
      <strong>New order</strong>
      <input placeholder="Customer name" value={customer} onChange={(e) => setCustomer(e.target.value)} required />
      <select value={productId} onChange={(e) => setProductId(e.target.value)}>
        {products.map((p) => (
          <option key={p.id} value={p.id}>
            {p.sku} — {p.name} (stock {p.stockQuantity})
          </option>
        ))}
      </select>
      <input type="number" min="1" value={quantity} onChange={(e) => setQuantity(e.target.value)} />
      <button className="btn btn-primary">Create order</button>
    </form>
  );
}
