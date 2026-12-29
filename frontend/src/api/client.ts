export interface AuthResponse {
  token: string;
  email: string;
  fullName: string;
  role: string;
  expiresAtUtc: string;
}

export interface Product {
  id: number;
  sku: string;
  name: string;
  category: string;
  unit: string;
  unitPrice: number;
  stockQuantity: number;
  reorderLevel: number;
  isLowStock: boolean;
  isActive: boolean;
}

export interface OrderItem {
  productId: number;
  productSku: string;
  productName: string;
  quantity: number;
  unitPrice: number;
  lineTotal: number;
}

export interface OrderHistory {
  fromStatus: string | null;
  toStatus: string;
  changedBy: string;
  note: string | null;
  createdAtUtc: string;
}

export interface Order {
  id: number;
  orderNumber: string;
  customerName: string;
  status: string;
  totalAmount: number;
  createdBy: string;
  createdAtUtc: string;
  items: OrderItem[];
  history: OrderHistory[];
  nextStatuses: string[];
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface DashboardStats {
  totalProducts: number;
  lowStockProducts: number;
  totalOrders: number;
  pendingOrders: number;
  ordersInProgress: number;
  inventoryValue: number;
  openOrdersValue: number;
}

const TOKEN_KEY = 'warehouse-orders-token';
const USER_KEY = 'warehouse-orders-user';

export const session = {
  get token() {
    return localStorage.getItem(TOKEN_KEY);
  },
  get user(): AuthResponse | null {
    const raw = localStorage.getItem(USER_KEY);
    return raw ? (JSON.parse(raw) as AuthResponse) : null;
  },
  save(auth: AuthResponse) {
    localStorage.setItem(TOKEN_KEY, auth.token);
    localStorage.setItem(USER_KEY, JSON.stringify(auth));
  },
  clear() {
    localStorage.removeItem(TOKEN_KEY);
    localStorage.removeItem(USER_KEY);
  },
};

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers: Record<string, string> = { 'Content-Type': 'application/json' };
  if (session.token) headers.Authorization = `Bearer ${session.token}`;
  const response = await fetch(path, { ...init, headers });
  if (!response.ok) {
    let message = `Request failed (${response.status})`;
    try {
      const body = await response.json();
      if (body?.error) message = body.error;
    } catch {
      /* keep default message */
    }
    if (response.status === 401) session.clear();
    throw new Error(message);
  }
  return (await response.json()) as T;
}

export const api = {
  login: (email: string, password: string) =>
    request<AuthResponse>('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({ email, password }),
    }),
  stats: () => request<DashboardStats>('/api/dashboard/stats'),
  products: (search: string, lowStockOnly: boolean) =>
    request<PagedResult<Product>>(
      `/api/products?pageSize=50&lowStockOnly=${lowStockOnly}&search=${encodeURIComponent(search)}`,
    ),
  lowStock: () => request<Product[]>('/api/inventory/low-stock'),
  createProduct: (body: unknown) =>
    request<Product>('/api/products', { method: 'POST', body: JSON.stringify(body) }),
  adjustStock: (productId: number, quantityDelta: number, reason: string) =>
    request<Product>(`/api/products/${productId}/stock-movements`, {
      method: 'POST',
      body: JSON.stringify({
        type: quantityDelta >= 0 ? 'Inbound' : 'Outbound',
        quantityDelta,
        reason,
      }),
    }),
  orders: (status: string, search: string) =>
    request<PagedResult<Order>>(
      `/api/orders?pageSize=50&search=${encodeURIComponent(search)}${status ? `&status=${status}` : ''}`,
    ),
  createOrder: (customerName: string, productId: number, quantity: number) =>
    request<Order>('/api/orders', {
      method: 'POST',
      body: JSON.stringify({ customerName, items: [{ productId, quantity }] }),
    }),
  changeOrderStatus: (orderId: number, toStatus: string) =>
    request<Order>(`/api/orders/${orderId}/status`, {
      method: 'PATCH',
      body: JSON.stringify({ toStatus, note: `Changed from dashboard to ${toStatus}` }),
    }),
};
